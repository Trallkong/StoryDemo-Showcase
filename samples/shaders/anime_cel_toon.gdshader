shader_type spatial;
render_mode diffuse_toon, specular_disabled, cull_back;

// =============================================================================
// Godot 4.8 Genshin-Style Anime Cel-Shading Shader for A-01 (character_A01.glb)
// Pair with Next Pass inverted-hull or Godot 4.8 StandardMaterial3D stencil_mode
// (face outline ~0.002, body/clothing outline ~0.005).
// =============================================================================

uniform sampler2D albedo_texture : source_color, filter_linear_mipmap;
uniform vec4 albedo_tint : source_color = vec4(1.0, 1.0, 1.0, 1.0);
uniform float albedo_scale : hint_range(0.2, 1.5) = 0.86;
uniform vec4 shadow_tint : source_color = vec4(0.68, 0.58, 0.62, 1.0);
uniform float shadow_light_factor : hint_range(0.0, 1.0) = 0.42;
uniform float shadow_threshold : hint_range(-0.5, 0.8) = 0.08;
uniform float shadow_smoothness : hint_range(0.005, 0.25) = 0.045;
uniform float rim_strength : hint_range(0.0, 1.0) = 0.16;
uniform float rim_power : hint_range(1.0, 8.0) = 3.8;
uniform vec4 rim_color : source_color = vec4(1.0, 0.94, 0.92, 1.0);
uniform float flat_lit_boost : hint_range(0.0, 1.0) = 0.04;
uniform float direct_light_scale : hint_range(0.1, 2.0) = 0.74;
uniform float max_direct_light : hint_range(0.2, 2.0) = 0.92;
uniform float highlight_soft_clamp : hint_range(0.0, 1.0) = 0.90;

// Optional NPR+PBR hybrid maps & stylized features (disabled by default for backwards compatibility)
uniform bool use_normal_map = false;
uniform sampler2D normal_texture : hint_normal, filter_linear_mipmap;
uniform float normal_strength : hint_range(0.0, 2.0) = 0.65;

uniform bool use_orm_map = false;
uniform sampler2D orm_texture : hint_default_white, filter_linear_mipmap;
uniform float ao_strength : hint_range(0.0, 1.0) = 0.45;
uniform float roughness_scale : hint_range(0.05, 2.0) = 1.0;
uniform float metallic_scale : hint_range(0.0, 2.0) = 1.0;

uniform float specular_strength : hint_range(0.0, 1.5) = 0.0;
uniform vec4 specular_tint : source_color = vec4(1.0, 0.98, 0.96, 1.0);

uniform bool use_matcap = false;
uniform sampler2D matcap_texture : source_color, hint_default_white, filter_linear_mipmap, repeat_disable;
uniform float matcap_strength : hint_range(0.0, 1.5) = 0.0;

uniform bool use_face_sdf = false;
uniform sampler2D face_sdf_texture : hint_default_white, filter_linear, repeat_disable;
uniform float face_sdf_smoothness : hint_range(0.005, 0.25) = 0.045;
uniform vec3 face_forward_world = vec3(0.0, 0.0, -1.0);
uniform vec3 face_right_world = vec3(1.0, 0.0, 0.0);

void fragment() {
	vec4 tex = texture(albedo_texture, UV) * albedo_tint;
	vec3 base_col = tex.rgb * albedo_scale;

	if (use_normal_map) {
		NORMAL_MAP = texture(normal_texture, UV).rgb;
		NORMAL_MAP_DEPTH = normal_strength;
	}

	float ao = 1.0;
	float metallic = 0.0;
	if (use_orm_map) {
		vec3 orm = texture(orm_texture, UV).rgb;
		ao = mix(1.0, orm.r, ao_strength);
		metallic = clamp(orm.b * metallic_scale, 0.0, 1.0);
	}

	base_col *= ao;
	vec3 extra_emission = base_col * flat_lit_boost;

	if (use_matcap && matcap_strength > 0.001) {
		// Godot fragment NORMAL is in view space (+X right, +Y up); flip Y for PNG image top = +Y
		vec2 mc_uv = clamp(vec2(NORMAL.x * 0.5 + 0.5, 0.5 - NORMAL.y * 0.5), vec2(0.01), vec2(0.99));
		vec3 mc_col = texture(matcap_texture, mc_uv).rgb;
		base_col = mix(base_col, base_col * (0.55 + mc_col * 0.90), clamp(matcap_strength * 0.65, 0.0, 0.85));
		extra_emission += mc_col * mix(vec3(1.0), base_col, metallic) * matcap_strength * 0.35;
	}

	ALBEDO = base_col;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	// Subtle ambient fill keeps skin & pastel tones clean without washing out in lit PBR scenes
	EMISSION = extra_emission;
}

void light() {
	float ndotl = dot(NORMAL, LIGHT);
	float ramp = smoothstep(shadow_threshold - shadow_smoothness, shadow_threshold + shadow_smoothness, ndotl);

	if (use_face_sdf) {
		vec3 light_world = normalize((INV_VIEW_MATRIX * vec4(LIGHT, 0.0)).xyz);
		vec3 l_h = vec3(light_world.x, 0.0, light_world.z);
		float lh_len = length(l_h);
		vec3 f_h = normalize(vec3(face_forward_world.x, 0.0, face_forward_world.z) + vec3(0.0, 0.0, 1e-5));
		vec3 r_h = normalize(vec3(face_right_world.x, 0.0, face_right_world.z) + vec3(1e-5, 0.0, 0.0));
		if (lh_len > 0.001) {
			l_h /= lh_len;
			float f_dot = dot(l_h, f_h);
			float r_dot = dot(l_h, r_h);
			float light_angle_norm = clamp(0.5 - 0.5 * f_dot, 0.0, 1.0);
			// In aila_face_sdf.png, high sdf.r is at u=1 (left cheek); flip UV2.x when light is on right
			vec2 sdf_uv = (r_dot > 0.0) ? vec2(1.0 - UV2.x, UV2.y) : UV2;
			vec3 sdf_sample = texture(face_sdf_texture, clamp(sdf_uv, vec2(0.0), vec2(1.0))).rgb;
			float soft = max(0.01, face_sdf_smoothness * (0.6 + 0.8 * sdf_sample.b));
			float sdf_ramp = smoothstep(light_angle_norm - soft, light_angle_norm + soft, sdf_sample.r);
			ramp = mix(ramp, sdf_ramp, sdf_sample.g);
		}
	}

	vec3 shadow_col = shadow_tint.rgb * shadow_light_factor;
	vec3 cel_color = mix(shadow_col, vec3(1.0), ramp);

	// Soft anime rim highlight when backlit
	float fresnel = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), rim_power);
	float rim_mask = fresnel * smoothstep(-0.15, 0.45, ndotl) * rim_strength;

	// Optional stylized toon specular lobe driven by ORM roughness/metallic
	vec3 spec_contrib = vec3(0.0);
	if (specular_strength > 0.001) {
		float rough = 0.85;
		float met = 0.0;
		if (use_orm_map) {
			vec3 orm = texture(orm_texture, UV).rgb;
			rough = clamp(orm.g * roughness_scale, 0.08, 1.0);
			met = clamp(orm.b * metallic_scale, 0.0, 1.0);
		}
		vec3 h_vec = normalize(LIGHT + VIEW);
		float ndoth = max(dot(NORMAL, h_vec), 0.0);
		float shininess = mix(96.0, 12.0, rough);
		float raw_spec = pow(ndoth, shininess);
		float toon_spec = smoothstep(0.35, 0.65, raw_spec) * ramp;
		spec_contrib = mix(specular_tint.rgb, ALBEDO, met * 0.7) * (toon_spec * specular_strength);
	}

	vec3 raw_contrib = (ALBEDO * cel_color + rim_color.rgb * rim_mask + spec_contrib) * ATTENUATION * (LIGHT_COLOR / PI) * direct_light_scale;
	vec3 ceiling = max(ALBEDO * max_direct_light + rim_color.rgb * (rim_strength * 0.35) + specular_tint.rgb * (specular_strength * 0.25), vec3(0.05));
	vec3 headroom = clamp(1.0 - DIFFUSE_LIGHT / ceiling, 0.0, 1.0);
	DIFFUSE_LIGHT += raw_contrib * mix(vec3(1.0), headroom, highlight_soft_clamp);
}
