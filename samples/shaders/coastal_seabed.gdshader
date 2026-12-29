shader_type spatial;
render_mode cull_back, diffuse_burley, specular_schlick_ggx;

uniform sampler2D rock_albedo : source_color, repeat_enable, filter_linear_mipmap;
uniform sampler2D rock_normal : hint_normal, repeat_enable, filter_linear_mipmap;
uniform sampler2D rock_roughness : repeat_enable, filter_linear_mipmap;

uniform vec3 dry_sand_color : source_color = vec3(0.76, 0.67, 0.53);
uniform vec3 seabed_sand_color : source_color = vec3(0.42, 0.39, 0.31);
uniform vec3 cliff_tint : source_color = vec3(0.78, 0.76, 0.74);

varying vec3 v_world_pos;
varying vec3 v_world_normal;

float hash21(vec2 p) {
	p = fract(p * vec2(234.34, 435.345));
	p += dot(p, p + 34.23);
	return fract(p.x * p.y);
}

float value_noise(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	float a = hash21(i);
	float b = hash21(i + vec2(1.0, 0.0));
	float c = hash21(i + vec2(0.0, 1.0));
	float d = hash21(i + vec2(1.0, 1.0));
	return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}

void vertex() {
	v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	v_world_normal = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
}

void fragment() {
	vec3 n_world = normalize(v_world_normal);
	vec2 world_uv = v_world_pos.xz * 0.14;

	// Subtle multi-scale organic sand grain (no regular striping)
	float sand_macro = value_noise(v_world_pos.xz * 0.16);
	float sand_mid = value_noise(v_world_pos.xz * 0.85 + vec2(4.2, -2.7));
	float sand_grain = value_noise(v_world_pos.xz * 7.5);

	vec3 sand_col = mix(dry_sand_color * 0.92, dry_sand_color * 1.07, sand_macro);
	sand_col *= mix(0.96, 1.04, sand_grain);

	// Blend submerged seabed sand smoothly
	float submerged_mask = 1.0 - smoothstep(-0.85, 0.25, v_world_pos.y);
	sand_col = mix(sand_col, seabed_sand_color * mix(0.88, 1.12, sand_macro), submerged_mask);

	// Wet shoreline swash band pulsing softly with surf
	float swash_line = 0.68 + 0.20 * sin(TIME * 0.85 + v_world_pos.x * 0.06);
	float wet_mask = 1.0 - smoothstep(swash_line - 0.18, swash_line + 0.45, v_world_pos.y);
	wet_mask = clamp(wet_mask, 0.0, 1.0);
	sand_col *= mix(1.0, 0.56, wet_mask);

	// Headland pebbly rock/shingle on steeper slopes or elevated flanks
	vec3 rock_col = texture(rock_albedo, world_uv).rgb * cliff_tint;
	float rock_r = texture(rock_roughness, world_uv).r;
	vec3 rock_n = texture(rock_normal, world_uv).rgb;

	float slope_rock = 1.0 - smoothstep(0.79, 0.95, n_world.y);
	float elev_rock = smoothstep(2.8, 4.9, v_world_pos.y) * smoothstep(0.28, 0.65, sand_macro);
	float rock_mask = clamp(max(slope_rock, elev_rock * 0.78), 0.0, 1.0);

	// Darken wet rock near waterline
	rock_col *= mix(1.0, 0.54, wet_mask);

	float sand_rough = mix(0.92, 0.18, wet_mask);
	float final_rough = mix(sand_rough, mix(rock_r, 0.24, wet_mask), rock_mask);

	ALBEDO = mix(sand_col, rock_col, rock_mask);
	ROUGHNESS = clamp(final_rough, 0.14, 0.96);
	SPECULAR = mix(0.28, 0.62, wet_mask * (1.0 - rock_mask * 0.5));

	// Mix subtle organic sand normal with rock normal
	vec3 sand_n = vec3(0.5 + (sand_mid - 0.5) * 0.06, 0.5 + (sand_grain - 0.5) * 0.06, 1.0);
	NORMAL_MAP = mix(sand_n, rock_n, rock_mask);
	NORMAL_MAP_DEPTH = mix(0.22, 0.95, rock_mask);
}
