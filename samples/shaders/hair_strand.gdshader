shader_type spatial;
render_mode cull_disabled, depth_draw_opaque, specular_disabled;

// =============================================================================
// Anisotropic Hair-Strand Shader for Aila (layered 3D hair cards + scalp cap)
// Uses dual-lobe Kajiya-Kay specular highlights along the strand binormal,
// per-fiber tangent-shift & AO data map, and soft backlit subsurface scatter.
// =============================================================================

uniform sampler2D albedo_texture : source_color, filter_linear_mipmap, repeat_disable;
uniform sampler2D normal_texture : hint_normal, filter_linear_mipmap, repeat_disable;
uniform sampler2D data_texture : hint_default_white, filter_linear_mipmap, repeat_disable;

uniform bool use_alpha_scissor = true;
uniform float alpha_scissor : hint_range(0.05, 0.95) = 0.36;

uniform vec4 root_tint : source_color = vec4(0.86, 0.78, 0.82, 1.0);
uniform vec4 tip_tint : source_color = vec4(1.04, 1.00, 1.02, 1.0);
uniform float normal_strength : hint_range(0.0, 2.5) = 1.15;
uniform float ao_strength : hint_range(0.0, 1.0) = 0.60;
uniform float ambient_fill : hint_range(0.0, 1.0) = 0.18;

// Dual-lobe Kajiya-Kay anisotropic highlights
uniform float primary_shift : hint_range(-1.0, 1.0) = -0.14;
uniform float primary_exponent : hint_range(4.0, 256.0) = 96.0;
uniform float primary_strength : hint_range(0.0, 2.0) = 0.42;
uniform vec4 primary_color : source_color = vec4(1.0, 0.96, 0.98, 1.0);

uniform float secondary_shift : hint_range(-1.0, 1.0) = 0.22;
uniform float secondary_exponent : hint_range(2.0, 128.0) = 24.0;
uniform float secondary_strength : hint_range(0.0, 2.0) = 0.32;
uniform float shift_noise_strength : hint_range(0.0, 1.0) = 0.36;

// Backlit translucency & rim
uniform float scatter_strength : hint_range(0.0, 1.5) = 0.30;
uniform float rim_strength : hint_range(0.0, 1.0) = 0.20;
uniform float rim_power : hint_range(1.0, 8.0) = 3.5;

// Per-strand micro-flutter & wind bend (driven dynamically by SpringBoneSimulator3D)
uniform bool enable_strand_physics = true;
uniform vec3 hair_wind_world = vec3(0.08, 0.0, 0.06);
uniform float hair_wind_bend : hint_range(0.0, 0.06) = 0.015;
uniform float hair_flutter_strength : hint_range(0.0, 0.03) = 0.0020;
uniform float hair_flutter_speed : hint_range(0.0, 15.0) = 1.7;
uniform float hair_flutter_phase = 0.0;
uniform bool use_external_flutter_phase = false;

varying vec3 v_hair_dir_world;

float kajiya_kay_lobe(vec3 t_shifted, vec3 h, float exponent) {
	float tdoth = clamp(dot(t_shifted, h), -1.0, 1.0);
	float sin_th = sqrt(max(0.0, 1.0 - tdoth * tdoth));
	return pow(sin_th, exponent);
}

void vertex() {
	// UV.y goes 0 (root) -> 1 (tip), so mesh BINORMAL points along the hair strand
	v_hair_dir_world = (MODEL_MATRIX * vec4(BINORMAL, 0.0)).xyz;

	if (enable_strand_physics) {
		float tip_mask = smoothstep(0.30, 1.0, UV.y);
		tip_mask = pow(tip_mask, 1.5);

		float phase = UV.x * 23.0 + dot(VERTEX, vec3(1.8, 1.2, 1.8));
		float t_phase = use_external_flutter_phase ? hair_flutter_phase : (TIME * hair_flutter_speed);

		float w1 = sin(t_phase + phase);
		float w2 = cos(t_phase * 0.73 + phase * 1.17 + UV.y * 2.2);
		vec3 flutter_local = TANGENT * (w1 * hair_flutter_strength)
			+ NORMAL * ((0.25 + 0.75 * w2) * hair_flutter_strength * 0.55);

		vec3 wind_local = inverse(mat3(MODEL_MATRIX)) * hair_wind_world;
		vec3 offset = (wind_local * hair_wind_bend + flutter_local) * tip_mask;
		float dlen = length(offset);
		if (dlen > 0.026) {
			offset *= 0.026 / dlen;
		}
		VERTEX += offset;
	}
}

void fragment() {
	vec4 tex = texture(albedo_texture, UV);
	vec4 data = texture(data_texture, UV);

	if (use_alpha_scissor) {
		ALPHA = clamp(tex.a * 1.15, 0.0, 1.0);
		ALPHA_SCISSOR_THRESHOLD = alpha_scissor;
	}

	float strand_ao = mix(1.0, data.g, ao_strength);
	float fiber_var = mix(0.95, 1.05, data.b);
	float root_to_tip = use_alpha_scissor ? data.a : UV.y;
	vec3 grad_tint = mix(root_tint.rgb, tip_tint.rgb, root_to_tip);

	ALBEDO = tex.rgb * grad_tint * strand_ao * fiber_var;
	NORMAL_MAP = texture(normal_texture, UV).rgb;
	NORMAL_MAP_DEPTH = normal_strength;
	ROUGHNESS = 0.42;
	SPECULAR = 0.0;
	// Subtle ambient fill keeps pastel pink/mint hair clean inside dim scenes
	EMISSION = ALBEDO * ambient_fill;
}

void light() {
	vec4 data = texture(data_texture, UV);
	float shift_noise = (data.r - 0.5) * shift_noise_strength;
	float strand_ao = mix(1.0, data.g, ao_strength);
	float root_to_tip = use_alpha_scissor ? data.a : UV.y;

	// NORMAL is already camera-oriented for cull_disabled back faces
	vec3 n = normalize(NORMAL);

	// Wrapped hair diffuse gives soft silk falloff instead of harsh plastic shading
	float ndotl = dot(n, LIGHT);
	float wrap_diffuse = clamp((ndotl + 0.45) / 1.45, 0.0, 1.0);
	// Soft shadow tinting preserves pastel hair hue in shadowed regions
	vec3 shadow_col = mix(ALBEDO * vec3(0.86, 0.76, 0.82), ALBEDO, wrap_diffuse);

	// Orthogonalize strand direction against surface normal in view space
	vec3 t_view = (VIEW_MATRIX * vec4(v_hair_dir_world, 0.0)).xyz;
	float t_len = length(t_view);
	vec3 t_dir = t_len > 0.0001 ? (t_view / t_len) : vec3(0.0, -1.0, 0.0);
	t_dir = t_dir - n * dot(t_dir, n);
	float o_len = length(t_dir);
	t_dir = o_len > 0.0001 ? (t_dir / o_len) : normalize(cross(n, vec3(1.0, 0.0, 0.0)));

	vec3 h = normalize(LIGHT + VIEW);
	vec3 t1 = normalize(t_dir + n * (primary_shift + shift_noise));
	vec3 t2 = normalize(t_dir + n * (secondary_shift + shift_noise));

	float spec_gate = smoothstep(-0.18, 0.32, ndotl) * strand_ao;
	float spec1 = kajiya_kay_lobe(t1, h, primary_exponent) * primary_strength * spec_gate;
	float spec2 = kajiya_kay_lobe(t2, h, secondary_exponent) * secondary_strength * spec_gate;

	// Backlit hair translucency + soft rim highlight
	float back_dot = pow(clamp(dot(VIEW, -LIGHT), 0.0, 1.0), 3.0);
	float scatter = back_dot * scatter_strength * mix(0.4, 1.0, root_to_tip);
	float fresnel = pow(1.0 - clamp(dot(n, VIEW), 0.0, 1.0), rim_power);
	float rim = fresnel * smoothstep(-0.2, 0.45, ndotl) * rim_strength;

	vec3 hair_spec = primary_color.rgb * spec1 + ALBEDO * (spec2 * 1.15 + scatter + rim);
	DIFFUSE_LIGHT += (shadow_col + hair_spec) * ATTENUATION * LIGHT_COLOR / PI;
}
