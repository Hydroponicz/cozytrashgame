// Overlay used to highlight the piece of trash the tongs are aimed at.
// Applied as GeometryInstance3D.material_overlay, so it works on any mesh.
shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, cull_back, shadows_disabled, fog_disabled;

uniform vec4 glow_color : source_color = vec4(1.0, 0.8, 0.35, 1.0);
uniform float strength = 1.0;

void vertex() {
	VERTEX += NORMAL * 0.003;
}

void fragment() {
	float f = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), 2.0);
	float pulse = 0.75 + 0.25 * sin(TIME * 7.0);
	ALBEDO = glow_color.rgb * (f * 1.1 + 0.12) * pulse * strength;
}
