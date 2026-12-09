// Cel / toon shader for Cozy Trash.
// Two hard-ish light bands + warm rim + optional toon specular "glint".
// Shadow colour comes from the (warm) ambient light set in the WorldEnvironment,
// so lighting stays consistent across every object that uses this shader.
// You can apply this shader to imported models too: create a ShaderMaterial,
// point it at this file and plug your texture into `albedo_texture`.
shader_type spatial;

uniform vec4 albedo : source_color = vec4(1.0);
uniform sampler2D albedo_texture : source_color, filter_linear_mipmap, repeat_enable, hint_default_white;
uniform vec2 uv_scale = vec2(1.0);
uniform bool use_vertex_color = false;

// Lighting ramp
uniform float band_low : hint_range(0.0, 1.0) = 0.08;   // where shadow -> mid
uniform float band_high : hint_range(0.0, 1.0) = 0.55;  // where mid -> full light
uniform float mid_tone : hint_range(0.0, 1.0) = 0.55;   // brightness of the middle band
uniform float band_softness : hint_range(0.001, 0.3) = 0.03;

// Extras
uniform float rim_amount : hint_range(0.0, 1.0) = 0.18;
uniform float shine : hint_range(0.0, 2.0) = 0.0;       // toon specular, use for metal cans
uniform float shine_size : hint_range(0.0, 1.0) = 0.25;
uniform vec4 emission : source_color = vec4(0.0, 0.0, 0.0, 1.0);
uniform float emission_energy = 0.0;

// Skips the screen-space ink outline for this material (used for grabbable trash).
// Works by writing roughness 0 into the normal/roughness buffer, which the outline
// shader reads as a mask. Lighting here is custom, so roughness has no other effect.
uniform bool no_outline = false;

// Vertex / MultiMesh colours are authored as sRGB, like the albedo uniform.
vec3 srgb_to_linear(vec3 c) {
	return mix(pow((c + 0.055) / 1.055, vec3(2.4)), c / 12.92, lessThan(c, vec3(0.04045)));
}

void vertex() {
	UV *= uv_scale;
}

void fragment() {
	vec3 c = albedo.rgb * texture(albedo_texture, UV).rgb;
	if (use_vertex_color) {
		c *= srgb_to_linear(COLOR.rgb);
	}
	ALBEDO = c;
	ROUGHNESS = no_outline ? 0.0 : 1.0;
	SPECULAR = 0.0;
	EMISSION = emission.rgb * emission_energy;
}

void light() {
	float ndl = clamp(dot(NORMAL, LIGHT), 0.0, 1.0);
	float lit = ndl * ATTENUATION;
	float b1 = smoothstep(band_low - band_softness, band_low + band_softness, lit);
	float b2 = smoothstep(band_high - band_softness, band_high + band_softness, lit);
	float ramp = b1 * mid_tone + b2 * (1.0 - mid_tone);
	DIFFUSE_LIGHT += LIGHT_COLOR / PI * ramp;

	// Rim light only on the lit side, gives that soft storybook edge.
	float rim = 1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0);
	rim = smoothstep(0.62, 0.68, rim) * b1;
	DIFFUSE_LIGHT += LIGHT_COLOR / PI * rim * rim_amount;

	// Toon specular glint.
	if (shine > 0.0) {
		vec3 h = normalize(LIGHT + VIEW);
		float s = pow(clamp(dot(NORMAL, h), 0.0, 1.0), mix(256.0, 16.0, shine_size));
		s = smoothstep(0.45, 0.5, s) * ATTENUATION;
		SPECULAR_LIGHT += LIGHT_COLOR * s * shine;
	}
}
