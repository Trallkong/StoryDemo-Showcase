@tool
extends SpringBoneSimulator3D

@export var ignore_root_movement: bool = false
@export var wind_direction: Vector3 = Vector3(0.76, 0.04, 0.64)
@export var ambient_wind_strength: float = 0.24
@export var gust_strength: float = 0.16
@export var air_drag_strength: float = 0.42
@export var max_external_force: float = 1.65
@export var shader_flutter_base: float = 0.0038
@export var shader_flutter_speed_base: float = 2.8

@export var setup_hair_now: bool = false:
	set(v):
		if v:
			_setup_hair()
		setup_hair_now = false

var _hair_materials: Array[ShaderMaterial] = []
var _prev_world_pos: Vector3 = Vector3.ZERO
var _has_prev_pos: bool = false
var _smoothed_vel: Vector3 = Vector3.ZERO
var _time: float = 0.0

func _ready() -> void:
	if Engine.is_editor_hint():
		return
	_cache_hair_materials()
	_prev_world_pos = global_position
	_has_prev_pos = true
	reset()

func _physics_process(delta: float) -> void:
	if Engine.is_editor_hint() or delta <= 0.0:
		return

	var cur_pos := global_position
	if not _has_prev_pos:
		_prev_world_pos = cur_pos
		_has_prev_pos = true
		return

	var disp := cur_pos - _prev_world_pos
	_prev_world_pos = cur_pos
	if disp.length() > 1.5:
		reset()
		_smoothed_vel = Vector3.ZERO
		return

	var inst_vel := disp / delta
	_smoothed_vel = _smoothed_vel.lerp(inst_vel, clampf(delta * 10.0, 0.0, 1.0))
	_time += delta

	# Ambient multi-wave breeze + gust
	var w_dir := wind_direction.normalized() if wind_direction.length_squared() > 0.0001 else Vector3(0.76, 0.04, 0.64)
	var gust := 0.5 + 0.35 * sin(_time * 1.45) + 0.15 * sin(_time * 2.9 + 1.1)
	var wind_vec := w_dir * (ambient_wind_strength + gust_strength * gust)
	var cross_dir := Vector3(-w_dir.z, 0.0, w_dir.x)
	if cross_dir.length_squared() > 0.0001:
		cross_dir = cross_dir.normalized()
	var cross_vec := cross_dir * (sin(_time * 2.1) * ambient_wind_strength * 0.25)

	# Aerodynamic air drag opposing horizontal movement + upward float while falling
	var drag_vec := -Vector3(_smoothed_vel.x, 0.0, _smoothed_vel.z) * air_drag_strength
	drag_vec.y += clampf(-_smoothed_vel.y * 0.16, 0.0, 0.65)

	var force := wind_vec + cross_vec + drag_vec
	if force.length() > max_external_force:
		force = force.normalized() * max_external_force
	external_force = force

	# Per-chain asynchronous phase-shifted gravity ripple so hair locks sway organically
	var count := setting_count
	for i in range(count):
		var phase := _time * (2.2 + 0.18 * float(i)) + float(i) * 1.37
		var gdir := Vector3(sin(phase) * 0.08, -1.0, cos(phase * 0.83) * 0.06).normalized()
		set_gravity_direction(i, gdir)

	# Synchronize per-strand vertex shader micro-flutter and wind bend
	var speed := _smoothed_vel.length()
	var flutter_amp := shader_flutter_base + clampf(speed * 0.0014, 0.0, 0.0065)
	var flutter_spd := shader_flutter_speed_base + clampf(speed * 1.15, 0.0, 5.5)
	for mat in _hair_materials:
		mat.set_shader_parameter("hair_wind_world", force)
		mat.set_shader_parameter("hair_flutter_strength", flutter_amp)
		mat.set_shader_parameter("hair_flutter_speed", flutter_spd)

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
					if "Scalp" in mat.resource_name:
						mat.set_shader_parameter("enable_strand_physics", false)
					else:
						mat.set_shader_parameter("enable_strand_physics", true)
						var rid := mat.get_rid()
						if not seen.has(rid):
							seen[rid] = true
							_hair_materials.append(mat)

func _setup_hair() -> void:
	influence = 0.92

	var chains := [
		# [root_bone, end_bone, radius, stiffness, drag, gravity]
		["Ahoge_01",       "Ahoge_03",       0.012, 2.6, 0.24, 0.08],
		["HairBangs_C_01", "HairBangs_C_02", 0.014, 4.2, 0.48, 0.12],
		["HairFront_L_01", "HairFront_L_03", 0.014, 2.8, 0.42, 0.18],
		["HairFront_R_01", "HairFront_R_03", 0.014, 2.8, 0.42, 0.18],
		["HairSide_L_01",  "HairSide_L_03",  0.014, 2.2, 0.38, 0.22],
		["HairSide_R_01",  "HairSide_R_03",  0.014, 2.2, 0.38, 0.22],
		["HairBack_L_01",  "HairBack_L_03",  0.014, 1.6, 0.34, 0.28],
		["HairBack_C_01",  "HairBack_C_03",  0.014, 1.6, 0.34, 0.28],
		["HairBack_R_01",  "HairBack_R_03",  0.014, 1.6, 0.34, 0.28],
	]

	setting_count = chains.size()
	for i in range(chains.size()):
		var c = chains[i]
		set_root_bone_name(i, c[0])
		set_end_bone_name(i, c[1])
		set_extend_end_bone(i, true)
		set_end_bone_length(i, 0.055)
		set_radius(i, c[2])
		set_stiffness(i, c[3])
		set_drag(i, c[4])
		set_gravity(i, c[5])
		if ignore_root_movement:
			set_center_from(i, CENTER_FROM_NODE)
			set_center_node(i, NodePath("../../.."))
		else:
			set_center_from(i, CENTER_FROM_WORLD_ORIGIN)
			set_center_node(i, NodePath(""))

	var edited_root := get_tree().edited_scene_root if get_tree() else null

	# 1. Head skull collider (prevents inward face/head clipping without puffing bangs)
	var head_col := get_node_or_null("HeadCollider") as SpringBoneCollisionSphere3D
	if head_col == null:
		head_col = SpringBoneCollisionSphere3D.new()
		head_col.name = "HeadCollider"
		add_child(head_col)
		if edited_root:
			head_col.owner = edited_root
	head_col.bone_name = "Head"
	head_col.radius = 0.082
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
	collar_col.radius = 0.092
	collar_col.position_offset = Vector3(0.0, 0.092, -0.008)
