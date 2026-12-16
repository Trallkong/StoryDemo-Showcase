# =============================================================================
# Over-The-Shoulder (OTS) Camera Controller Excerpt (Godot 4.8 + PhantomCamera3D)
# =============================================================================
# Excerpted from the private project's CameraController for technical showcase.
# Demonstrates:
#   1. Camera-space lateral offset & shoulder swap (left/right shoulder toggle)
#   2. Anti-wall-clipping lateral PhysicsRayQueryParameters3D retraction
#   3. Frame-rate-independent exponential smoothing for aim zoom, FOV, and spring arm
# =============================================================================

@export_group("Over The Shoulder")
@export var over_the_shoulder_enabled: bool = false
@export var shoulder_offset_x: float = 0.42
@export var shoulder_height: float = 1.38
@export var default_spring_length: float = 1.65
@export var min_spring_length: float = 0.95
@export var max_spring_length: float = 4.0
@export var default_fov: float = 68.0
@export var sprint_fov_bonus: float = 5.0
@export var shoulder_smooth_speed: float = 12.0
@export var shoulder_wall_margin: float = 0.18

@export_group("Over The Shoulder Aim")
@export var enable_aim_zoom: bool = true
@export var aim_spring_length: float = 1.05
@export var aim_shoulder_offset_x: float = 0.46
@export var aim_shoulder_height: float = 1.42
@export var aim_fov: float = 52.0
@export var aim_transition_speed: float = 12.0
@export var aim_sensitivity_scale: float = 0.65
@export var aim_character_turn_speed: float = 14.0

@export_group("Over The Shoulder Swap")
@export var allow_shoulder_swap: bool = true

var target: Node3D
var third_person: bool = true
var third_person_camera: PhantomCamera3D
var _yaw: float = 0.0
var _target_spring_arm_length: float = 1.65
var _shoulder_side: float = 1.0 # +1.0 = right shoulder (character on left), -1.0 = left shoulder
var _current_lateral_offset: float = 0.0
var _current_height: float = 0.0
var _current_fov: float = 68.0
var _is_aiming: bool = false
var _aim_blend: float = 0.0


func swap_shoulder() -> void:
	_shoulder_side = -_shoulder_side


func is_aiming() -> bool:
	return _is_aiming


func _get_camera_yaw_rad() -> float:
	var yaw_rad := deg_to_rad(_yaw)
	if third_person and third_person_camera:
		yaw_rad += third_person_camera.horizontal_rotation_offset
	return yaw_rad


func _get_camera_right_vector() -> Vector3:
	return Basis.IDENTITY.rotated(Vector3.UP, _get_camera_yaw_rad()).x


# Casts a ray from the character's spine along the camera-right vector so the
# shoulder offset pulls inward smoothly instead of clipping into adjacent walls.
func _compute_safe_lateral_offset(desired_lateral: float, desired_height: float, camera_right: Vector3) -> float:
	if not target or not target.is_inside_tree() or not third_person_camera or absf(desired_lateral) <= 0.001:
		return desired_lateral
	var world_3d := target.get_world_3d()
	if not world_3d:
		return desired_lateral
	var spine_pos := target.global_position + Vector3(0.0, desired_height, 0.0)
	var side_sign := signf(desired_lateral)
	var ray_end := spine_pos + camera_right * (desired_lateral + side_sign * shoulder_wall_margin)
	var query := PhysicsRayQueryParameters3D.create(
		spine_pos,
		ray_end,
		third_person_camera.collision_mask
	)
	if target is CollisionObject3D:
		query.exclude = [(target as CollisionObject3D).get_rid()]
	query.hit_from_inside = false
	var hit := world_3d.direct_space_state.intersect_ray(query)
	if hit.is_empty():
		return desired_lateral
	var hit_dist: float = spine_pos.distance_to(hit["position"] as Vector3)
	var max_safe := maxf(0.0, hit_dist - shoulder_wall_margin)
	return side_sign * minf(absf(desired_lateral), max_safe)


func _apply_ots_offset_immediate() -> void:
	if not third_person_camera:
		return
	var camera_right := _get_camera_right_vector()
	var desired_height := lerpf(shoulder_height, aim_shoulder_height, _aim_blend)
	var desired_lateral := lerpf(shoulder_offset_x, aim_shoulder_offset_x, _aim_blend) * _shoulder_side
	_current_height = desired_height
	_current_lateral_offset = _compute_safe_lateral_offset(desired_lateral, desired_height, camera_right)
	third_person_camera.set_follow_offset(camera_right * _current_lateral_offset + Vector3(0.0, _current_height, 0.0))


func _update_over_the_shoulder(delta: float, locked: bool) -> void:
	var aim_alpha := 1.0 - exp(-aim_transition_speed * delta)
	_aim_blend = lerpf(_aim_blend, 1.0 if _is_aiming else 0.0, aim_alpha)

	var desired_height := lerpf(shoulder_height, aim_shoulder_height, _aim_blend)
	var desired_lateral := lerpf(shoulder_offset_x, aim_shoulder_offset_x, _aim_blend) * _shoulder_side
	var camera_right := _get_camera_right_vector()
	var safe_lateral := _compute_safe_lateral_offset(desired_lateral, desired_height, camera_right)

	# Retract faster when pulling away from a wall than when recovering outward
	var pulling_in := absf(safe_lateral) < absf(_current_lateral_offset) and signf(safe_lateral) == signf(_current_lateral_offset)
	var lateral_speed := shoulder_smooth_speed * (2.0 if pulling_in else 1.0)
	_current_lateral_offset = lerpf(_current_lateral_offset, safe_lateral, 1.0 - exp(-lateral_speed * delta))
	_current_height = lerpf(_current_height, desired_height, aim_alpha)
	third_person_camera.set_follow_offset(camera_right * _current_lateral_offset + Vector3(0.0, _current_height, 0.0))

	var desired_spring := lerpf(_target_spring_arm_length, minf(_target_spring_arm_length, aim_spring_length), _aim_blend)
	third_person_camera.spring_length = lerpf(third_person_camera.spring_length, desired_spring, aim_alpha)

	if third_person_camera.camera_3d_resource != null:
		var is_sprinting := not _is_aiming and not locked \
			and Input.is_action_pressed("sprint") \
			and Input.get_vector("move_left", "move_right", "move_forward", "move_backward").length_squared() > 0.01
		var target_fov := lerpf(default_fov + (sprint_fov_bonus if is_sprinting else 0.0), aim_fov, _aim_blend)
		_current_fov = lerpf(_current_fov, target_fov, aim_alpha)
		third_person_camera.set_fov(_current_fov)
