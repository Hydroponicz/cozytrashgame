using System;
using Godot;

namespace CozyTrash;

/// <summary>Procedural placeholder meshes (crumpled, flat-shaded, cel friendly).</summary>
public static class ProcMesh
{
    /// <summary>
    /// Copies the first surface of <paramref name="src"/>, scales it, pushes vertices around
    /// with 3D noise and rebuilds flat normals, giving a crumpled / faceted look.
    /// Displacement depends only on the original position, so seams never crack.
    /// </summary>
    public static ArrayMesh Crumple(Mesh src, int seed, float amount, float frequency,
        Vector3 scale, Func<Vector3, Color> colorAt = null, Func<Vector3, Vector3> warp = null)
    {
        var arrays = src.SurfaceGetArrays(0);
        var verts = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var idxVar = arrays[(int)Mesh.ArrayType.Index];
        int[] idx = idxVar.VariantType == Variant.Type.Nil ? null : idxVar.AsInt32Array();

        var noise = new FastNoiseLite
        {
            Seed = seed,
            Frequency = frequency,
            NoiseType = FastNoiseLite.NoiseTypeEnum.Simplex,
        };

        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        st.SetSmoothGroup(uint.MaxValue); // flat shading

        int count = idx?.Length ?? verts.Length;
        for (int i = 0; i < count; i++)
        {
            var p = verts[idx?[i] ?? i];
            var q = p * scale;
            if (warp != null) q = warp(q);
            var n = new Vector3(
                noise.GetNoise3D(p.X * 100f, p.Y * 100f, p.Z * 100f),
                noise.GetNoise3D(p.X * 100f + 31.7f, p.Y * 100f, p.Z * 100f),
                noise.GetNoise3D(p.X * 100f, p.Y * 100f - 17.3f, p.Z * 100f + 5.1f));
            q += n * amount;
            if (colorAt != null) st.SetColor(colorAt(p));
            st.AddVertex(q);
        }

        st.GenerateNormals();
        return st.Commit();
    }

    /// <summary>A plain flat-shaded copy (no crumple), optionally vertex coloured.</summary>
    public static ArrayMesh Faceted(Mesh src, Func<Vector3, Color> colorAt = null)
        => Crumple(src, 0, 0f, 1f, Vector3.One, colorAt);

    public static MeshInstance3D Instance(Mesh mesh, Material mat, Node3D parent = null,
        Vector3? pos = null, bool shadows = true)
    {
        var mi = new MeshInstance3D
        {
            Mesh = mesh,
            MaterialOverride = mat,
            CastShadow = shadows ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
        };
        if (pos.HasValue) mi.Position = pos.Value;
        parent?.AddChild(mi);
        return mi;
    }
}
