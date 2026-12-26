@tool
extends SpringBoneSimulator3D

@export var ignore_root_movement: bool = true
@export var wind_direction: Vector3 = Vector3(0.76, 0.04, 0.64)
@export var ambient_wind_strength: float = 0.05
@export var gust_strength: float = 0.035
@export var air_drag_strength: float = 0.14
@export var run_lift_strength: float = 0.045
@export var inertia_strength: float = 0.18
@export var vertical_inertia_strength: float = 0.14
@export var fall_lift_strength: float = 0.16
@export var yaw_inertia_strength: float = 0.07
@export var stride_sway_strength: float = 0.24
@export var stride_bounce_strength: float = 0.16
@export var vel_fast_rate: float = 10.0
@export var vel_slow_rate: float = 3.0
@export var force_smooth_rate: float = 14.0
@export var max_external_force: float = 1.05
@export var shader_flutter_base: float = 0.0014
@export var shader_flutter_speed_base: float = 1.5

@export var setup_hair_now: bool = false:
	set(v):
		if v:
			_setup_hair()
		setup_hair_now = false

var _hair_materials: Array[ShaderMaterial] = []
var _face_material: ShaderMaterial = null
var _head_bone_idx: int = -1
var _prev_world_pos: Vector3 = Vector3.ZERO
var _prev_yaw: float = 0.0
var _has_prev_state: bool = false
var _vel_fast: Vector3 = Vector3.ZERO
var _vel_slow: Vector3 = Vector3.ZERO
var _smoothed_yaw_vel: float = 0.0
var _smoothed_force: Vector3 = Vector3.ZERO
var _time: float = 0.0
var _stride_phase: float = 0.0
var _ripple_phase: float = 0.0
var _flutter_phase: float = 0.0

func _ready() -> void:
	if Engine.is_editor_hint():
		return
	_cache_hair_materials()
	_cache_face_material()
	var skel := get_parent() as Node3D
	var start_pos := skel.global_position if skel else global_position
	var fwd := skel.global_basis.z if skel else global_basis.z
	_prev_world_pos = start_pos
	_prev_yaw = atan2(fwd.x, fwd.z)
	_has_prev_state = true
	_vel_fast = Vector3.ZERO
	_vel_slow = Vector3.ZERO
	_smoothed_yaw_vel = 0.0
	_smoothed_force = Vector3.ZERO
	_time = 0.0
	_stride_phase = 0.0
	_ripple_phase = 0.0
	_flutter_phase = 0.0

	# Keep center_node on the parent Skeleton3D so SpringBoneCollision3D stays aligned
	# at any distance from world origin (avoids Godot Issue #125026).
	for i in range(setting_count):
		if ignore_root_movement:
			set_center_from(i, CENTER_FROM_NODE)
			set_center_node(i, NodePath(".."))
		else:
			set_center_from(i, CENTER_FROM_WORLD_ORIGIN)
			set_center_node(i, NodePath(""))

	# Workaround for Godot 4.8 direct main_scene boot bug where SpringBoneSimulator3D
	# produces zero output unless activated after the scene tree finishes entering.
	active = false
	call_deferred("_activate_simulator")

func _activate_simulator() -> void:
	if not is_inside_tree():
		return
	var skel := get_parent() as Node3D
	if skel != null:
		_prev_world_pos = skel.global_position
		var fwd := skel.global_basis.z
		_prev_yaw = atan2(fwd.x, fwd.z)
	active = true
	reset()

func _physics_process(delta: float) -> void:
	if Engine.is_editor_hint() or delta <= 0.0:
		return

	var skel := get_parent() as Node3D
	var cur_pos := skel.global_position if skel else global_position
	var cur_fwd := skel.global_basis.z if skel else global_basis.z
	var cur_yaw := atan2(cur_fwd.x, cur_fwd.z)

	if not _has_prev_state:
		_prev_world_pos = cur_pos
		_prev_yaw = cur_yaw
		_has_prev_state = true
		return

	var disp := cur_pos - _prev_world_pos
	_prev_world_pos = cur_pos
	var dyaw := wrapf(cur_yaw - _prev_yaw, -PI, PI)
	_prev_yaw = cur_yaw

	if disp.length() > 1.5:
		_vel_fast = Vector3.ZERO
		_vel_slow = Vector3.ZERO
		_smoothed_yaw_vel = 0.0
		_smoothed_force = Vector3.ZERO
		_stride_phase = 0.0
		_ripple_phase = 0.0
		reset()
		return

	var inst_vel := disp / delta
	var alpha_fast := 1.0 - exp(-vel_fast_rate * delta)
	var alpha_slow := 1.0 - exp(-vel_slow_rate * delta)
	_vel_fast = _vel_fast.lerp(inst_vel, alpha_fast)
	_vel_slow = _vel_slow.lerp(inst_vel, alpha_slow)

	var inst_yaw_vel := clampf(dyaw / delta, -12.0, 12.0)
	_smoothed_yaw_vel = lerpf(_smoothed_yaw_vel, inst_yaw_vel, 1.0 - exp(-6.0 * delta))
	_time += delta

	# Calm low-frequency ambient breeze + gentle gust
	var w_dir := wind_direction.normalized() if wind_direction.length_squared() > 0.0001 else Vector3(0.76, 0.04, 0.64)
	var gust := 0.5 + 0.35 * sin(_time * 0.65) + 0.15 * sin(_time * 1.15 + 1.1)
	var wind_vec := w_dir * (ambient_wind_strength + gust_strength * gust)
	var cross_dir := Vector3(-w_dir.z, 0.0, w_dir.x)
	if cross_dir.length_squared() > 0.0001:
		cross_dir = cross_dir.normalized()
	var cross_vec := cross_dir * (sin(_time * 0.85) * ambient_wind_strength * 0.25)

	# Steady aerodynamic air drag (world space) opposing smoothed horizontal velocity + upward lift
	var horiz_vel := Vector3(_vel_slow.x, 0.0, _vel_slow.z)
	var horiz_speed := horiz_vel.length()
	var move_factor := smoothstep(0.15, 1.35, horiz_speed)
	var drag_vec := -horiz_vel * air_drag_strength
	drag_vec.y += clampf(horiz_speed * run_lift_strength, 0.0, 0.95) + clampf(-_vel_slow.y * fall_lift_strength, 0.0, 0.85)

	# Band-pass inertial lag for smooth start/stop/jump/land follow-through (no 1-frame snap)
	var vel_delta := _vel_fast - _vel_slow
	var inertia_vec := -Vector3(vel_delta.x, 0.0, vel_delta.z) * inertia_strength
	inertia_vec.y += clampf(-vel_delta.y * vertical_inertia_strength, -0.95, 0.95)

	# Smooth yaw-turn lateral swirl opposite the back hair's swing direction
	var right_dir := Vector3.UP.cross(-cur_fwd)
	if right_dir.length_squared() > 0.0001:
		right_dir = right_dir.normalized()
	else:
		right_dir = Vector3.RIGHT
	var yaw_vec := -right_dir * clampf(_smoothed_yaw_vel * yaw_inertia_strength, -1.15, 1.15)

	# Rhythmic low-frequency stride sway & bounce synchronized to movement cadence (monotonically integrated)
	var stride_hz := lerpf(1.75, 2.85, clampf((horiz_speed - 0.8) / 3.0, 0.0, 1.0))
	_stride_phase = fposmod(_stride_phase + delta * (TAU * stride_hz), TAU * 1000.0)
	var stride_vec := right_dir * (sin(_stride_phase) * stride_sway_strength * move_factor)
	stride_vec.y += sin(_stride_phase * 2.0) * stride_bounce_strength * move_factor

	var target_force := wind_vec + cross_vec + drag_vec + inertia_vec + yaw_vec + stride_vec
	if target_force.length() > max_external_force:
		target_force = target_force.normalized() * max_external_force
	_smoothed_force = _smoothed_force.lerp(target_force, 1.0 - exp(-force_smooth_rate * delta))

	# SpringBoneSimulator3D interprets external_force in center_node local space
	if ignore_root_movement and skel != null:
		external_force = skel.global_basis.orthonormalized().inverse() * _smoothed_force
	else:
		external_force = _smoothed_force

	# Gentle slow per-chain phase-shifted gravity ripple (monotonically integrated phase)
	var rip_rate := lerpf(0.90, 2.0, move_factor)
	_ripple_phase = fposmod(_ripple_phase + delta * rip_rate, TAU * 1000.0)
	var rip_x := lerpf(0.035, 0.12, move_factor)
	var rip_z := lerpf(0.025, 0.09, move_factor)
	var count := setting_count
	for i in range(count):
		var acc_scale := 0.25 if i >= 9 else 1.0
		var phase := _ripple_phase * (1.0 + 0.07 * float(i)) + float(i) * 1.37
		var gdir := Vector3(sin(phase) * rip_x * acc_scale, -1.0, cos(phase * 0.83) * rip_z * acc_scale).normalized()
		set_gravity_direction(i, gdir)

	# Keep Face SDF head orientation synchronized in world space every physics frame
	if _face_material != null and _head_bone_idx >= 0 and skel is Skeleton3D:
		var skeleton := skel as Skeleton3D
		var head_world := skeleton.global_transform * skeleton.get_bone_global_pose(_head_bone_idx)
		var f_world := (-head_world.basis.z).normalized()
		var r_world := head_world.basis.x.normalized()
		_face_material.set_shader_parameter("face_forward_world", f_world)
		_face_material.set_shader_parameter("face_right_world", r_world)

	# Synchronize per-strand vertex shader micro-flutter with monotonically integrated phase
	var speed := _vel_slow.length()
	var flutter_amp := shader_flutter_base + clampf(speed * 0.0007, 0.0, 0.0028)
	var flutter_spd := shader_flutter_speed_base + clampf(speed * 0.42, 0.0, 1.5)
	_flutter_phase = fposmod(_flutter_phase + delta * flutter_spd, TAU * 1000.0)
	for mat in _hair_materials:
		mat.set_shader_parameter("use_external_flutter_phase", true)
		mat.set_shader_parameter("hair_wind_world", _smoothed_force)
		mat.set_shader_parameter("hair_flutter_strength", flutter_amp)
		mat.set_shader_parameter("hair_flutter_phase", _flutter_phase)

func _cache_hair_materials() -> void:
	_hair_materials.clear()
	var skel := get_parent()
	if skel == null:
		return
	var seen := {}
	for child in skel.get_children():
		if child is MeshInstance3D and "Hair" in child.name and child.mesh != null:
			for s in range(child.mesh.get_surface_count()):
				var mat: Material = child.get_active_material(s)
				if mat is ShaderMaterial:
					if "Scalp" in mat.resource_name or "BaseCap" in mat.resource_name:
						mat.set_shader_parameter("enable_strand_physics", false)
					else:
						mat.set_shader_parameter("enable_strand_physics", true)
						mat.set_shader_parameter("use_external_flutter_phase", true)
						var rid := mat.get_rid()
						if not seen.has(rid):
							seen[rid] = true
							_hair_materials.append(mat)

func _cache_face_material() -> void:
	_face_material = null
	_head_bone_idx = -1
	var skel := get_parent() as Skeleton3D
	if skel == null:
		return
	_head_bone_idx = skel.find_bone("Head")
	var head_mesh := skel.get_node_or_null("Body_Head") as MeshInstance3D
	if head_mesh == null or head_mesh.mesh == null:
		return
	for s in range(head_mesh.mesh.get_surface_count()):
		var mat: Material = head_mesh.get_active_material(s)
		if mat is ShaderMaterial:
			var sm := mat as ShaderMaterial
			if bool(sm.get_shader_parameter("use_face_sdf")) or ("Face" in sm.resource_name):
				_face_material = sm
				return

func _setup_hair() -> void:
	influence = 0.94

	var chains := [
		# [root_bone, end_bone, radius, stiffness, drag, gravity, extend_length]
		["Ahoge_01",         "Ahoge_03",         0.010, 1.40, 0.38, 0.04, 0.048],
		["HairBangs_C_01",   "HairBangs_C_02",   0.011, 1.20, 0.48, 0.08, 0.048],
		["HairFront_L_01",   "HairFront_L_03",   0.011, 0.80, 0.42, 0.14, 0.048],
		["HairFront_R_01",   "HairFront_R_03",   0.011, 0.80, 0.42, 0.14, 0.048],
		["HairSide_L_01",    "HairSide_L_03",    0.011, 0.60, 0.38, 0.16, 0.048],
		["HairSide_R_01",    "HairSide_R_03",    0.011, 0.60, 0.38, 0.16, 0.048],
		["HairBack_L_01",    "HairBack_L_03",    0.011, 0.48, 0.36, 0.20, 0.048],
		["HairBack_C_01",    "HairBack_C_03",    0.011, 0.48, 0.36, 0.20, 0.048],
		["HairBack_R_01",    "HairBack_R_03",    0.011, 0.48, 0.36, 0.20, 0.048],
		["OrangeStrap_R_01", "OrangeStrap_R_03", 0.014, 0.95, 0.48, 0.35, 0.055],
		["IDTag_L_01",       "IDTag_L_01",       0.014, 1.35, 0.52, 0.40, 0.065],
		["Pouch_L_01",       "Pouch_L_01",       0.024, 2.20, 0.58, 0.25, 0.050],
		["WristChain_R_01",  "WristChain_R_02",  0.008, 1.15, 0.46, 0.38, 0.035],
	]

	setting_count = chains.size()
	for i in range(chains.size()):
		var c = chains[i]
		set_root_bone_name(i, c[0])
		set_end_bone_name(i, c[1])
		set_extend_end_bone(i, true)
		set_end_bone_length(i, c[6])
		set_radius(i, c[2])
		set_stiffness(i, c[3])
		set_drag(i, c[4])
		set_gravity(i, c[5])
		if ignore_root_movement:
			set_center_from(i, CENTER_FROM_NODE)
			set_center_node(i, NodePath(".."))
		else:
			set_center_from(i, CENTER_FROM_WORLD_ORIGIN)
			set_center_node(i, NodePath(""))

	var edited_root := get_tree().edited_scene_root if get_tree() else null

	# 1. Head skull collider (prevents inward face/head clipping without rest-pose penetration)
	var head_col := get_node_or_null("HeadCollider") as SpringBoneCollisionSphere3D
	if head_col == null:
		head_col = SpringBoneCollisionSphere3D.new()
		head_col.name = "HeadCollider"
		add_child(head_col)
		if edited_root:
			head_col.owner = edited_root
	head_col.bone_name = "Head"
	head_col.radius = 0.076
	head_col.position_offset = Vector3(0.0, 0.102, 0.004)

	# 2. Neck capsule collider
	var neck_col := get_node_or_null("NeckCollider") as SpringBoneCollisionCapsule3D
	if neck_col == null:
		neck_col = SpringBoneCollisionCapsule3D.new()
		neck_col.name = "NeckCollider"
		add_child(neck_col)
		if edited_root:
			neck_col.owner = edited_root
	neck_col.bone_name = "Neck"
	neck_col.radius = 0.044
	neck_col.height = 0.11
	neck_col.position_offset = Vector3(0.0, 0.035, 0.0)

	# 3. UpperChest / jacket collar collider
	var collar_col := get_node_or_null("CollarCollider") as SpringBoneCollisionSphere3D
	if collar_col == null:
		collar_col = SpringBoneCollisionSphere3D.new()
		collar_col.name = "CollarCollider"
		add_child(collar_col)
		if edited_root:
			collar_col.owner = edited_root
	collar_col.bone_name = "UpperChest"
	collar_col.radius = 0.078
	collar_col.position_offset = Vector3(0.0, 0.076, -0.014)

	# 4. Pelvis sphere collider (keeps strap, ID tag & pouch outside hips)
	var pelvis_col := get_node_or_null("PelvisCollider") as SpringBoneCollisionSphere3D
	if pelvis_col == null:
		pelvis_col = SpringBoneCollisionSphere3D.new()
		pelvis_col.name = "PelvisCollider"
		add_child(pelvis_col)
		if edited_root:
			pelvis_col.owner = edited_root
	pelvis_col.bone_name = "Hips"
	pelvis_col.radius = 0.135
	pelvis_col.position_offset = Vector3.ZERO

	# 5. Thigh capsule colliders (keeps orange strap & O-ring outside legs during sprint)
	for side_info in [["ThighCollider_L", "LeftUpperLeg"], ["ThighCollider_R", "RightUpperLeg"]]:
		var thigh_col := get_node_or_null(side_info[0]) as SpringBoneCollisionCapsule3D
		if thigh_col == null:
			thigh_col = SpringBoneCollisionCapsule3D.new()
			thigh_col.name = side_info[0]
			add_child(thigh_col)
			if edited_root:
				thigh_col.owner = edited_root
		thigh_col.bone_name = side_info[1]
		thigh_col.radius = 0.072
		thigh_col.height = 0.34
		thigh_col.position_offset = Vector3(0.0, 0.17, 0.0)
