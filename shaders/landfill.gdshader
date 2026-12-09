// The trash mountain's surface: a cel-shaded patchwork of compacted garbage
// (black bags, grey plastic, cardboard, white bags, blue tarps, dirt), drawn
// procedurally from world position so it needs no textures.
// Vertex colour R = how much garbage covers the ground (0 = bare dirt), G = road.
shader_type spatial;

uniform vec4 dirt_color : source_color = vec4(0.58, 0.47, 0.37, 1.0);
uniform vec4 road_color : source_color = vec4(0.47, 0.40, 0.34, 1.0);
uniform vec4 far_color : source_color = vec4(0.47, 0.42, 0.40, 1.0);
uniform float cell_scale = 2.4;      // garbage "pieces" per metre
uniform float patch_scale = 0.07;    // size of the big colour patches

// toon lighting (same ramp as toon.gdshader)
uniform float band_low : hint_range(0.0, 1.0) = 0.08;
uniform float band_high : hint_range(0.0, 1.0) = 0.55;
uniform float mid_tone : hint_range(0.0, 1.0) = 0.55;
uniform float band_softness : hint_range(0.001, 0.3) = 0.03;
uniform float rim_amount : hint_range(0.0, 1.0) = 0.12;

varying vec3 wpos;

vec3 to_linear(vec3 c) {
	return mix(pow((c + 0.055) / 1.055, vec3(2.4)), c / 12.92, lessThan(c, vec3(0.04045)));
}

vec2 hash2(vec2 p) {
	p = vec2(dot(p, vec2(127.1, 311.7)), dot(p, vec2(269.5, 183.3)));
	return fract(sin(p) * 43758.5453);
}

float hash1(vec2 p) {
	return fract(sin(dot(p, vec2(41.3, 289.1))) * 15731.743);
}

// x = distance to nearest cell point, y = F2 - F1 (edge closeness), z = cell id
vec3 voronoi(vec2 x) {
	vec2 n = floor(x);
	vec2 f = fract(x);
	float f1 = 8.0;
	float f2 = 8.0;
	vec2 id = n;
	for (int j = -1; j <= 1; j++) {
		for (int i = -1; i <= 1; i++) {
			vec2 g = vec2(float(i), float(j));
			vec2 r = g + hash2(n + g) - f;
			float d = dot(r, r);
			if (d < f1) {
				f2 = f1;
				f1 = d;
				id = n + g;
			} else if (d < f2) {
				f2 = d;
			}
		}
	}
	return vec3(sqrt(f1), sqrt(f2) - sqrt(f1), hash1(id));
}

vec3 garbage(float id) {
	if (id < 0.20) return vec3(0.17, 0.16, 0.19);   // black bags
	if (id < 0.33) return vec3(0.55, 0.55, 0.56);   // grey plastic
	if (id < 0.46) return vec3(0.66, 0.50, 0.34);   // cardboard
	if (id < 0.56) return vec3(0.50, 0.40, 0.31);   // muck
	if (id < 0.66) return vec3(0.90, 0.88, 0.83);   // white bags
	if (id < 0.73) return vec3(0.27, 0.45, 0.70);   // blue tarp
	if (id < 0.79) return vec3(0.45, 0.58, 0.40);   // faded green
	if (id < 0.85) return vec3(0.75, 0.30, 0.26);   // red
	if (id < 0.90) return vec3(0.89, 0.74, 0.32);   // yellow
	if (id < 0.95) return vec3(0.86, 0.62, 0.66);   // pink
	return vec3(0.33, 0.62, 0.60);                  // teal
}

void vertex() {
	wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	// slight Y skew stops slopes from stretching the pattern too much
	vec2 uv = vec2(wpos.x + wpos.y * 0.35, wpos.z - wpos.y * 0.35) * cell_scale;
	vec3 v = voronoi(uv);
	vec3 col = garbage(v.z);
	col *= 0.82 + 0.3 * hash1(floor(uv * 3.1) + v.z);       // shade variation per piece
	col *= mix(0.42, 1.0, smoothstep(0.0, 0.09, v.y));     // dark gaps between pieces

	// big patches: some areas are mostly muck, others mostly bags
	vec3 p = voronoi(wpos.xz * patch_scale);
	col = mix(col, col * vec3(0.78, 0.72, 0.66), step(0.7, p.z));
	col = mix(col, dirt_color.rgb * 0.9, step(p.z, 0.15) * 0.6);

	// fade the busy pattern into a flat colour in the distance (no shimmering)
	float fw = length(fwidth(uv));
	col = mix(col, far_color.rgb, smoothstep(0.35, 1.1, fw));

	float trash = COLOR.r;
	float road = COLOR.g;
	vec3 base = mix(dirt_color.rgb * (0.9 + 0.15 * hash1(floor(wpos.xz * 1.7))), col, trash);
	base = mix(base, road_color.rgb, road * 0.9);

	ALBEDO = to_linear(base);
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
}

void light() {
	float ndl = clamp(dot(NORMAL, LIGHT), 0.0, 1.0);
	float lit = ndl * ATTENUATION;
	float b1 = smoothstep(band_low - band_softness, band_low + band_softness, lit);
	float b2 = smoothstep(band_high - band_softness, band_high + band_softness, lit);
	DIFFUSE_LIGHT += LIGHT_COLOR / PI * (b1 * mid_tone + b2 * (1.0 - mid_tone));
	float rim = smoothstep(0.62, 0.68, 1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0)) * b1;
	DIFFUSE_LIGHT += LIGHT_COLOR / PI * rim * rim_amount;
}
