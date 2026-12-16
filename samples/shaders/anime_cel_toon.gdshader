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

void fragment() {
	vec4 tex = texture(albedo_texture, UV) * albedo_tint;
	ALBEDO = tex.rgb * albedo_scale;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	// Subtle ambient fill keeps skin & pastel tones clean without washing out in lit PBR scenes
	EMISSION = ALBEDO * flat_lit_boost;
}

void light() {
	float ndotl = dot(NORMAL, LIGHT);
	float ramp = smoothstep(shadow_threshold - shadow_smoothness, shadow_threshold + shadow_smoothness, ndotl);
	vec3 shadow_col = shadow_tint.rgb * shadow_light_factor;
	vec3 cel_color = mix(shadow_col, vec3(1.0), ramp);

	// Soft anime rim highlight when backlit
	float fresnel = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), rim_power);
	float rim_mask = fresnel * smoothstep(-0.15, 0.45, ndotl) * rim_strength;

	vec3 raw_contrib = (ALBEDO * cel_color + rim_color.rgb * rim_mask) * ATTENUATION * (LIGHT_COLOR / PI) * direct_light_scale;
	vec3 ceiling = max(ALBEDO * max_direct_light + rim_color.rgb * (rim_strength * 0.35), vec3(0.05));
	vec3 headroom = clamp(1.0 - DIFFUSE_LIGHT / ceiling, 0.0, 1.0);
	DIFFUSE_LIGHT += raw_contrib * mix(vec3(1.0), headroom, highlight_soft_clamp);
}
