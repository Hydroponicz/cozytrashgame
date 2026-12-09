// Screen-space ink outline (depth + normal edge detection).
// Lives on a full-screen quad parented to the player camera, so every object
// in the world gets the same consistent cel-shaded outline, including the
// models you import later (no per-mesh outline setup needed).
shader_type spatial;
render_mode unshaded, fog_disabled, depth_test_disabled, depth_draw_never, cull_disabled, shadows_disabled;

uniform sampler2D depth_tex : hint_depth_texture, filter_nearest;
uniform sampler2D normal_tex : hint_normal_roughness_texture, filter_nearest;

uniform vec4 line_color : source_color = vec4(0.24, 0.14, 0.11, 1.0);
uniform float thickness = 1.3;           // in pixels
uniform float depth_threshold = 0.035;   // relative depth jump that counts as an edge
uniform float normal_threshold = 0.6;
uniform float fade_start = 30.0;
uniform float fade_end = 85.0;

void vertex() {
	POSITION = vec4(VERTEX.xy, 1.0, 1.0);
}

float lin_depth(vec2 uv, mat4 inv_proj) {
	float d = texture(depth_tex, uv).r;
	vec4 v = inv_proj * vec4(uv * 2.0 - 1.0, d, 1.0);
	return -v.z / v.w;
}

vec3 view_normal(vec2 uv) {
	return normalize(texture(normal_tex, uv).xyz * 2.0 - 1.0);
}

// Godot packs a static/dynamic flag into the roughness channel; undo it.
float roughness_at(vec2 uv) {
	float r = texture(normal_tex, uv).w;
	if (r > 0.5) {
		r = 1.0 - r;
	}
	return r / (127.0 / 255.0);
}

void fragment() {
	vec2 px = thickness / VIEWPORT_SIZE;
	vec2 uv = SCREEN_UV;

	float d0 = lin_depth(uv, INV_PROJECTION_MATRIX);
	float d1 = lin_depth(uv + vec2(px.x, 0.0), INV_PROJECTION_MATRIX);
	float d2 = lin_depth(uv - vec2(px.x, 0.0), INV_PROJECTION_MATRIX);
	float d3 = lin_depth(uv + vec2(0.0, px.y), INV_PROJECTION_MATRIX);
	float d4 = lin_depth(uv - vec2(0.0, px.y), INV_PROJECTION_MATRIX);

	float dmin = min(d0, min(min(d1, d2), min(d3, d4)));
	float ddiff = max(max(d1 - d0, d2 - d0), max(d3 - d0, d4 - d0)); // only outer side draws
	float depth_edge = step(depth_threshold * d0 + 0.02, ddiff);

	vec3 n0 = view_normal(uv);
	float ndiff = (1.0 - dot(n0, view_normal(uv + vec2(px.x, 0.0))))
		+ (1.0 - dot(n0, view_normal(uv - vec2(px.x, 0.0))))
		+ (1.0 - dot(n0, view_normal(uv + vec2(0.0, px.y))))
		+ (1.0 - dot(n0, view_normal(uv - vec2(0.0, px.y))));
	float normal_edge = step(normal_threshold, ndiff) * step(dmin, fade_end);

	float edge = max(depth_edge, normal_edge);

	// Materials that write roughness 0 (grabbable trash) opt out of outlines,
	// both on themselves and on the pixels right around them.
	float mask = min(roughness_at(uv), min(
		min(roughness_at(uv + vec2(px.x, 0.0)), roughness_at(uv - vec2(px.x, 0.0))),
		min(roughness_at(uv + vec2(0.0, px.y)), roughness_at(uv - vec2(0.0, px.y)))));
	edge *= step(0.5, mask);
	float fade = 1.0 - smoothstep(fade_start, fade_end, dmin);

	ALBEDO = line_color.rgb;
	ALPHA = edge * fade * line_color.a;
}
