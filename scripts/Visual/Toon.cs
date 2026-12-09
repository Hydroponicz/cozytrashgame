using System.Collections.Generic;
using Godot;

namespace CozyTrash;

/// <summary>Shared toon materials, cached by their settings so meshes can batch.</summary>
public static class Toon
{
    static Shader _toon;
    static ShaderMaterial _hover;
    static readonly Dictionary<string, ShaderMaterial> Cache = new();

    public static Shader Shader => _toon ??= GD.Load<Shader>("res://shaders/toon.gdshader");

    public static ShaderMaterial HoverGlow => _hover ??= new ShaderMaterial
    {
        Shader = GD.Load<Shader>("res://shaders/hover_glow.gdshader"),
    };

    public static ShaderMaterial Mat(Color color, float shine = 0f, float rim = 0.18f,
        bool vertexColor = false, float emission = 0f, Color? emissionColor = null)
    {
        var ec = emissionColor ?? color;
        string key = $"{color.ToHtml()}|{shine:0.00}|{rim:0.00}|{vertexColor}|{emission:0.00}|{ec.ToHtml()}";
        if (Cache.TryGetValue(key, out var m)) return m;

        m = new ShaderMaterial { Shader = Shader };
        m.SetShaderParameter("albedo", color);
        m.SetShaderParameter("shine", shine);
        m.SetShaderParameter("rim_amount", rim);
        m.SetShaderParameter("use_vertex_color", vertexColor);
        if (emission > 0)
        {
            m.SetShaderParameter("emission", ec);
            m.SetShaderParameter("emission_energy", emission);
        }
        Cache[key] = m;
        return m;
    }

    static readonly Dictionary<Material, Material> NoOutlineCache = new();

    /// <summary>
    /// A copy of <paramref name="m"/> that the ink outline skips (grabbable trash has no
    /// black borders). Toon materials get <c>no_outline</c>; standard materials from custom
    /// models get roughness 0, which is the marker the outline shader looks for.
    /// Other shader materials are returned unchanged: write <c>ROUGHNESS = 0.0</c> in them.
    /// </summary>
    public static Material NoOutline(Material m)
    {
        if (m == null) return null;
        if (NoOutlineCache.TryGetValue(m, out var cached)) return cached;
        Material result = m;
        if (m is ShaderMaterial sm && sm.Shader == Shader)
        {
            var copy = (ShaderMaterial)sm.Duplicate();
            copy.SetShaderParameter("no_outline", true);
            result = copy;
        }
        else if (m is BaseMaterial3D bm)
        {
            var copy = (BaseMaterial3D)bm.Duplicate();
            copy.Roughness = 0f;
            copy.RoughnessTexture = null;
            result = copy;
        }
        NoOutlineCache[m] = result;
        return result;
    }

    /// <summary>Applies <see cref="NoOutline"/> to every surface of a mesh instance.</summary>
    public static void NoOutline(MeshInstance3D mi)
    {
        if (mi.MaterialOverride != null)
        {
            mi.MaterialOverride = NoOutline(mi.MaterialOverride);
            return;
        }
        if (mi.Mesh == null) return;
        for (int s = 0; s < mi.Mesh.GetSurfaceCount(); s++)
        {
            var m = mi.GetSurfaceOverrideMaterial(s) ?? mi.Mesh.SurfaceGetMaterial(s);
            if (m != null) mi.SetSurfaceOverrideMaterial(s, NoOutline(m));
        }
    }

    /// <summary>White base so vertex / multimesh instance colours show through.</summary>
    public static ShaderMaterial VertexColored(float shine = 0f, float emission = 0f)
        => Mat(Colors.White, shine, 0.18f, true, emission, Colors.White);
}

/// <summary>The warm, slightly desaturated palette used for placeholders.</summary>
public static class Palette
{
    public static readonly Color Ink = new("3d241c");
    public static readonly Color Asphalt = new("6e6570");
    public static readonly Color AsphaltDark = new("5c5560");
    public static readonly Color Sidewalk = new("d9c7b0");
    public static readonly Color Curb = new("c2ad96");
    public static readonly Color PathStone = new("e6d3b3");
    public static readonly Color Grass = new("9bb069");
    public static readonly Color GrassDark = new("80985a");
    public static readonly Color LineYellow = new("f2c14e");
    public static readonly Color LineWhite = new("f7efe2");
    public static readonly Color Wood = new("a8693f");
    public static readonly Color Bark = new("7a4e36");
    public static readonly Color MetalGreen = new("3f6b5c");
    public static readonly Color LampGlow = new("ffd38a");
    public static readonly Color Water = new("7cc3c9");

    public static readonly Color[] Buildings =
    {
        new("d9825b"), new("e8b07a"), new("c96f5e"), new("f0d3a2"), new("b7a07a"),
        new("e3a587"), new("a9b38a"), new("d6936b"), new("efc68f"), new("c98b7a"),
    };

    public static readonly Color[] Trims = { new("f7e8cf"), new("6f4a3a"), new("8a5a44"), new("f2dcc0") };
    public static readonly Color[] Awnings = { new("d9483b"), new("3f7f6e"), new("e39b2f"), new("5f7fb0"), new("b0566f") };
    public static readonly Color[] Foliage = { new("8fa25a"), new("b5a13c"), new("d98a3a"), new("c4642f"), new("7d9a55") };
    public static readonly Color[] Flowers = { new("f06e5b"), new("f7c548"), new("f2a0b8"), new("ffffff"), new("b48ad1") };
    public static readonly Color[] Bunting = { new("e85d4a"), new("f2c14e"), new("4f9d8a"), new("6a8fd0"), new("f29bb2"), new("f7efe2") };
}
