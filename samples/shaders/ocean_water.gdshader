shader_type spatial;
render_mode blend_mix, depth_draw_always, cull_back, diffuse_burley, specular_schlick_ggx;

// Ocean animation & wave parameters (synced with OceanWaveParams.cs)
uniform float ocean_time = 0.0;
uniform bool use_external_time = false;
uniform float wave_scale : hint_range(0.0, 3.0) = 1.0;
uniform float choppiness : hint_range(0.0, 1.5) = 1.0;

// vec4(dir.x, dir.z, wavelength, amplitude_base)
uniform vec4 wave_0 = vec4(0.17994, 0.98368, 56.0, 0.42);
uniform vec4 wave_1 = vec4(-0.32016, 0.94736, 37.0, 0.30);
uniform vec4 wave_2 = vec4(0.44000, 0.89800, 22.5, 0.22);
uniform vec4 wave_3 = vec4(-0.52002, 0.85415, 15.8, 0.16);
uniform vec4 wave_4 = vec4(0.10000, 0.99499, 11.4, 0.12);
uniform vec4 wave_5 = vec4(-0.25991, 0.96563, 8.1, 0.085);
uniform vec4 wave_6 = vec4(0.61992, 0.78466, 5.9, 0.062);
uniform vec4 wave_7 = vec4(-0.65998, 0.75128, 4.3, 0.044);

// Detail & foam textures
uniform sampler2D normal_map_a : hint_normal, repeat_enable, filter_linear_mipmap;
uniform sampler2D normal_map_b : hint_normal, repeat_enable, filter_linear_mipmap;
uniform sampler2D foam_noise_tex : repeat_enable, filter_linear_mipmap;

// Lighting (synced from OceanController.cs)
uniform vec3 sun_direction = vec3(-0.35, 0.42, -0.84);
uniform vec3 sun_color : source_color = vec3(1.0, 0.96, 0.88);
uniform float sun_energy = 1.0;

// Optical colors & absorption
uniform vec3 deep_color : source_color = vec3(0.010, 0.088, 0.175);
uniform vec3 shallow_color : source_color = vec3(0.030, 0.340, 0.385);
uniform vec3 sss_color : source_color = vec3(0.045, 0.72, 0.68);
uniform vec3 foam_color : source_color = vec3(0.94, 0.97, 0.99);
uniform vec3 absorption_coeff = vec3(0.40, 0.135, 0.075);

// Surface tuning
uniform float refraction_strength : hint_range(0.0, 0.15) = 0.042;
uniform float normal_strength : hint_range(0.0, 2.0) = 0.85;
uniform float water_roughness : hint_range(0.01, 0.5) = 0.036;
uniform float foam_amount : hint_range(0.0, 2.5) = 0.78;
uniform float sss_strength : hint_range(0.0, 2.5) = 0.58;
uniform float caustics_strength : hint_range(0.0, 2.0) = 0.62;

// Screen & depth textures
uniform sampler2D depth_texture : hint_depth_texture, repeat_disable, filter_nearest;
uniform sampler2D screen_texture : hint_screen_texture, repeat_disable, filter_linear_mipmap;

varying vec3 v_world_pos;
varying vec3 v_world_normal;
varying float v_wave_height;
varying float v_jacobian;
varying float v_cam_dist;

void eval_gerstner(
	vec4 w,
	vec2 base_xz,
	float t,
	float cell_size,
	float horizon_fade,
	inout vec3 disp,
	inout vec3 tangent,
	inout vec3 binormal
) {
	vec2 dir = w.xy;
	float wavelength = w.z;
	float amp_base = w.w;

	float k = TAU / wavelength;
	float omega = sqrt(9.81 * k);
	float a = amp_base * wave_scale;
	float q_a = min(a * choppiness, 0.78 / (8.0 * k));

	float nyquist = smoothstep(cell_size * 2.2, cell_size * 5.5, wavelength);
	float disp_weight = nyquist * horizon_fade;
	float norm_weight = mix(1.0, 0.35, 1.0 - horizon_fade);

	float phase = dot(dir, base_xz) * k - omega * t;
	float s = sin(phase);
	float co = cos(phase);

	float qk = q_a * k;
	float ak = a * k;

	disp += vec3(dir.x * q_a * co, a * s, dir.y * q_a * co) * disp_weight;

	tangent += vec3(
		-dir.x * dir.x * qk * s,
		dir.x * ak * co,
		-dir.x * dir.y * qk * s
	) * norm_weight;

	binormal += vec3(
		-dir.x * dir.y * qk * s,
		dir.y * ak * co,
		-dir.y * dir.y * qk * s
	) * norm_weight;
}

float hash21(vec2 p) {
	p = fract(p * vec2(123.34, 456.21));
	p += dot(p, p + 45.32);
	return fract(p.x * p.y);
}

float caustic_cell(vec2 uv) {
	vec2 g = floor(uv);
	vec2 f = fract(uv);
	float min_d1 = 1.0;
	float min_d2 = 1.0;
	for (int y = -1; y <= 1; y++) {
		for (int x = -1; x <= 1; x++) {
			vec2 o = vec2(float(x), float(y));
			vec2 r = o + vec2(hash21(g + o), hash21(g + o + 17.3)) - f;
			float d = length(r);
			if (d < min_d1) {
				min_d2 = min_d1;
				min_d1 = d;
			} else if (d < min_d2) {
				min_d2 = d;
			}
		}
	}
	float edge = clamp(min_d2 - min_d1, 0.0, 1.0);
	return pow(1.0 - smoothstep(0.0, 0.34, edge), 2.4);
}

float compute_caustics(vec2 xz, float t) {
	vec2 uv1 = xz * 0.42 + vec2(t * 0.09, -t * 0.14);
	vec2 uv2 = xz * 0.57 + vec2(-t * 0.11, t * 0.07) + vec2(3.1, 7.4);
	return clamp(caustic_cell(uv1) * 0.6 + caustic_cell(uv2) * 0.6, 0.0, 1.0);
}

vec3 unpack_world_normal(vec2 n_xy, float strength) {
	return vec3(n_xy.x * strength, 1.0, n_xy.y * strength);
}

void vertex() {
	float t = use_external_time ? ocean_time : TIME;
	vec3 world_base = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	float cam_dist = length(world_base.xz - CAMERA_POSITION_WORLD.xz);
	float cell_size = COLOR.r > 0.001 ? COLOR.r : 0.35;
	float horizon_fade = 1.0 - smoothstep(950.0, 1950.0, cam_dist);

	vec3 disp = vec3(0.0);
	vec3 tangent = vec3(1.0, 0.0, 0.0);
	vec3 binormal = vec3(0.0, 0.0, 1.0);

	eval_gerstner(wave_0, world_base.xz, t, cell_size, horizon_fade, disp, tangent, binormal);
	eval_gerstner(wave_1, world_base.xz, t, cell_size, horizon_fade, disp, tangent, binormal);
	eval_gerstner(wave_2, world_base.xz, t, cell_size, horizon_fade, disp, tangent, binormal);
	eval_gerstner(wave_3, world_base.xz, t, cell_size, horizon_fade, disp, tangent, binormal);
	eval_gerstner(wave_4, world_base.xz, t, cell_size, horizon_fade, disp, tangent, binormal);
	eval_gerstner(wave_5, world_base.xz, t, cell_size, horizon_fade, disp, tangent, binormal);
	eval_gerstner(wave_6, world_base.xz, t, cell_size, horizon_fade, disp, tangent, binormal);
	eval_gerstner(wave_7, world_base.xz, t, cell_size, horizon_fade, disp, tangent, binormal);

	VERTEX += disp;
	vec3 n_world = normalize(cross(binormal, tangent));
	if (n_world.y < 0.0) {
		n_world = -n_world;
	}

	NORMAL = n_world;
	v_world_pos = world_base + disp;
	v_world_normal = n_world;
	v_wave_height = disp.y;
	v_jacobian = tangent.x * binormal.z - tangent.z * binormal.x;
	v_cam_dist = cam_dist;
}

void fragment() {
	float t = use_external_time ? ocean_time : TIME;
	vec3 V_world = normalize(CAMERA_POSITION_WORLD - v_world_pos);
	vec3 L_sun = normalize(sun_direction);

	// 3 scrolling layers of world-space micro-ripple detail normals
	float dist_fade = 1.0 - smoothstep(45.0, 680.0, v_cam_dist);
	float near_fade = 1.0 - smoothstep(18.0, 220.0, v_cam_dist);

	vec2 uv_a = v_world_pos.xz * 0.065 + vec2(t * 0.028, t * 0.036);
	vec2 uv_b = v_world_pos.xz * 0.165 + vec2(-t * 0.042, t * 0.051);
	vec2 uv_c = v_world_pos.xz * 0.410 + vec2(t * 0.065, -t * 0.058);

	vec2 n1 = texture(normal_map_a, uv_a).rg * 2.0 - 1.0;
	vec2 n2 = texture(normal_map_b, uv_b).rg * 2.0 - 1.0;
	vec2 n3 = texture(normal_map_b, uv_c).rg * 2.0 - 1.0;

	vec2 detail_xy = (n1 * 0.55 + n2 * 0.35) * normal_strength * mix(0.28, 1.0, dist_fade)
		+ n3 * 0.24 * normal_strength * near_fade;

	vec3 N_base = normalize(v_world_normal);
	vec3 N_world = normalize(vec3(
		N_base.x + detail_xy.x * 0.45,
		max(0.25, N_base.y),
		N_base.z + detail_xy.y * 0.45
	));

	// Reconstruct background depth and world position safely (handles Forward+ reverse-Z)
	float depth_raw = texture(depth_texture, SCREEN_UV).r;
	bool is_sky = false;
	#if CURRENT_RENDERER == RENDERER_COMPATIBILITY
		if (depth_raw >= 0.99999) {
			is_sky = true;
		}
		vec3 ndc = vec3(SCREEN_UV * 2.0 - 1.0, depth_raw * 2.0 - 1.0);
	#else
		if (depth_raw <= 0.00001) {
			is_sky = true;
		}
		vec3 ndc = vec3(SCREEN_UV * 2.0 - 1.0, depth_raw);
	#endif

	float optical_depth = 100.0;
	float vertical_depth = 50.0;
	vec3 bg_world = v_world_pos - V_world * 100.0;

	if (!is_sky) {
		vec4 clip_bg = INV_PROJECTION_MATRIX * vec4(ndc, 1.0);
		vec3 view_bg = clip_bg.xyz / max(abs(clip_bg.w), 1e-6);
		vec4 world_bg_h = INV_VIEW_MATRIX * vec4(view_bg, 1.0);
		bg_world = world_bg_h.xyz / max(abs(world_bg_h.w), 1e-6);
		optical_depth = max(0.0, length(bg_world - v_world_pos));
		vertical_depth = max(0.0, v_world_pos.y - bg_world.y);
	}

	float shore_depth = min(vertical_depth, optical_depth);

	// Depth-guarded screen-space refraction
	float refract_fade = clamp(shore_depth * 0.85, 0.0, 1.0) * (1.0 - smoothstep(45.0, 260.0, v_cam_dist));
	vec2 refract_uv = clamp(
		SCREEN_UV + (N_world.xz - N_base.xz * 0.25) * refraction_strength * refract_fade,
		vec2(0.001),
		vec2(0.999)
	);

	float ref_depth_raw = texture(depth_texture, refract_uv).r;
	bool ref_valid = false;
	vec3 ref_bg_world = bg_world;
	float ref_optical_depth = optical_depth;
	float ref_vertical_depth = vertical_depth;

	#if CURRENT_RENDERER == RENDERER_COMPATIBILITY
		if (ref_depth_raw < 0.99999) {
			vec4 rc = INV_PROJECTION_MATRIX * vec4(vec3(refract_uv * 2.0 - 1.0, ref_depth_raw * 2.0 - 1.0), 1.0);
			vec3 rv = rc.xyz / max(abs(rc.w), 1e-6);
			vec4 rw = INV_VIEW_MATRIX * vec4(rv, 1.0);
			ref_bg_world = rw.xyz / max(abs(rw.w), 1e-6);
			if (dot(ref_bg_world - v_world_pos, -V_world) > 0.0) {
				ref_valid = true;
			}
		}
	#else
		if (ref_depth_raw > 0.00001) {
			vec4 rc = INV_PROJECTION_MATRIX * vec4(vec3(refract_uv * 2.0 - 1.0, ref_depth_raw), 1.0);
			vec3 rv = rc.xyz / max(abs(rc.w), 1e-6);
			vec4 rw = INV_VIEW_MATRIX * vec4(rv, 1.0);
			ref_bg_world = rw.xyz / max(abs(rw.w), 1e-6);
			if (dot(ref_bg_world - v_world_pos, -V_world) > 0.0) {
				ref_valid = true;
			}
		}
	#endif

	vec2 sample_uv = ref_valid ? refract_uv : SCREEN_UV;
	vec3 seabed_world = ref_valid ? ref_bg_world : bg_world;
	float final_optical = ref_valid ? max(0.0, length(seabed_world - v_world_pos)) : optical_depth;
	float final_vertical = ref_valid ? max(0.0, v_world_pos.y - seabed_world.y) : vertical_depth;

	vec3 refracted = texture(screen_texture, sample_uv).rgb;

	// Shallow-water caustics on the refracted seabed
	if (!is_sky && final_vertical < 6.5 && final_optical < 35.0) {
		float c_mask = (1.0 - smoothstep(1.2, 6.5, final_vertical))
			* smoothstep(0.04, 0.35, final_vertical)
			* (1.0 - smoothstep(15.0, 35.0, final_optical));
		float caust = compute_caustics(seabed_world.xz, t);
		refracted += sun_color * caust * caustics_strength * sun_energy * c_mask * 0.45;
	}

	// Beer-Lambert optical absorption
	vec3 transmittance = exp(-absorption_coeff * final_optical) * exp(-final_optical * 0.055);
	transmittance = clamp(transmittance, vec3(0.0), vec3(1.0));

	// Schlick Fresnel (F0 = 0.02 for seawater IOR 1.333)
	float n_dot_v = clamp(dot(N_world, V_world), 0.0, 1.0);
	float fresnel = 0.02 + 0.98 * pow(1.0 - n_dot_v, 5.0);

	// Water body scatter color (shallow turquoise near shore transitioning to deep ocean blue)
	float depth_mix = 1.0 - exp(-final_optical * 0.14);
	vec3 water_body = mix(shallow_color, deep_color, clamp(depth_mix, 0.0, 1.0));

	// Backlit translucent wave-crest subsurface scattering (SSS)
	// Blend warm sun color toward neutral white and attenuate cleanly at very low sun angles.
	vec3 sss_light = mix(vec3(1.0, 0.98, 0.94), sun_color, 0.42);
	float sun_up = mix(0.28, 1.0, smoothstep(0.02, 0.38, L_sun.y)) * smoothstep(-0.08, 0.08, L_sun.y);
	float back_lit = pow(clamp(dot(V_world, -L_sun), 0.0, 1.0), 3.2);
	float crest_factor = smoothstep(0.05, 0.90, v_wave_height);
	float grazing_scatter = pow(1.0 - n_dot_v, 2.4) * 0.22;
	vec3 sss_term = sss_color * sss_light * clamp(sun_energy, 0.05, 1.6) * sss_strength * sun_up
		* (back_lit * 0.90 + grazing_scatter) * (0.22 + 0.78 * crest_factor);

	// Dual-layer organic sea foam: crisp whitecap streaks + lacy shoreline surf
	float foam_tex_a = texture(foam_noise_tex, v_world_pos.xz * 0.14 + vec2(t * 0.02, t * 0.035)).r;
	float foam_tex_b = texture(foam_noise_tex, v_world_pos.xz * 0.38 - vec2(t * 0.032, -t * 0.026)).r;
	float foam_lace = smoothstep(0.36, 0.82, foam_tex_a * 0.58 + foam_tex_b * 0.58);

	float crest_compress = smoothstep(0.56, 0.22, v_jacobian) * smoothstep(0.22, 0.78, v_wave_height);
	float whitecap = smoothstep(0.46, 0.86, crest_compress * 1.55 + foam_lace * 0.42 - 0.28)
		* foam_lace;

	// Soft frothy shoreline contact without thick vertical stripes on pier pilings
	float contact_d = mix(vertical_depth, shore_depth, 0.20);
	float surf_wave = sin(shore_depth * 9.5 - t * 2.5 + foam_tex_a * 4.2) * 0.5 + 0.5;
	float contact_edge = (1.0 - smoothstep(0.0, 0.11, contact_d)) * smoothstep(0.22, 0.78, foam_tex_b * 0.72 + foam_tex_a * 0.42);
	float surf_zone = (1.0 - smoothstep(0.05, 1.25, shore_depth)) * pow(surf_wave, 1.6) * foam_lace;
	float shore_foam = clamp(contact_edge * 0.78 + surf_zone * 0.90, 0.0, 1.0);

	float foam = clamp((whitecap * 1.05 + shore_foam * 0.92) * foam_amount, 0.0, 1.0);

	// Slight roughness increase over distance (specular AA) prevents pixel sparkle at the horizon
	float dist_rough_boost = smoothstep(60.0, 850.0, v_cam_dist) * 0.10;
	float final_rough = mix(clamp(water_roughness + dist_rough_boost, 0.03, 0.22), 0.88, foam);

	// Crisp sun/moon sparkle path across wave facets
	vec3 half_vec = normalize(L_sun + V_world);
	float spec_tight = pow(max(dot(N_world, half_vec), 0.0), 420.0) * 1.85;
	float spec_broad = pow(max(dot(N_world, half_vec), 0.0), 64.0) * 0.18;
	vec3 sun_glitter = sun_color * max(sun_energy, 0.0) * (spec_tight + spec_broad) * (1.0 - foam);

	// Subtle cool sky sheen at night so moonlit waves remain visibly sculpted
	float night_factor = 1.0 - smoothstep(0.02, 0.22, sun_energy);
	vec3 night_sheen = vec3(0.015, 0.036, 0.068) * (0.35 + 0.65 * fresnel) * night_factor;

	// Physical channel separation: avoid double-lighting refracted seabed
	ALBEDO = mix(water_body * (1.0 - fresnel * 0.72), foam_color, foam);
	EMISSION = refracted * transmittance * (1.0 - fresnel) * (1.0 - foam)
		+ sss_term * (1.0 - foam)
		+ sun_glitter * 0.55
		+ night_sheen * (1.0 - foam);
	ROUGHNESS = final_rough;
	SPECULAR = mix(0.68, 0.12, foam);
	METALLIC = 0.0;
	ALPHA = clamp(smoothstep(0.0, 0.08, contact_d) + foam * 0.75, 0.0, 1.0);
	NORMAL = normalize((VIEW_MATRIX * vec4(N_world, 0.0)).xyz);
}
