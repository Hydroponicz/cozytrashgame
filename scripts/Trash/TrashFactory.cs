using System.Collections.Generic;
using Godot;

namespace CozyTrash;

/// <summary>
/// Builds the shared <see cref="TrashVariant"/>s (procedural placeholders, or your model
/// from TrashInfo.ScenePath) and spawns physics bodies from them.
/// </summary>
public static class TrashFactory
{
    public const int VariantsPerKind = 5;

    // While true, builders make the low-poly look used for distant (dormant) trash.
    static bool _low;
    static int Seg(int hi) => _low ? Mathf.Max(5, hi / 2) : hi;
    static int Ring(int hi) => _low ? Mathf.Max(1, hi / 3) : hi;
    static int Sub(int hi) => _low ? hi / 3 : hi;

    static readonly Dictionary<TrashKind, PhysicsMaterial> PhysMats = new();

    // ================================================================== bodies

    public static TrashItem CreateBody(TrashVariant v)
    {
        var info = v.Info;
        if (!PhysMats.TryGetValue(v.Kind, out var pm))
            PhysMats[v.Kind] = pm = new PhysicsMaterial { Bounce = info.Bounce, Friction = info.Friction };

        var item = new TrashItem
        {
            Name = v.Kind.ToString(),
            Kind = v.Kind,
            Variant = v,
            Mass = info.Mass,
            LinearDamp = info.LinearDamp,
            AngularDamp = info.AngularDamp,
            PhysicsMaterialOverride = pm,
            GripPoint = v.GripPoint,
            Radius = v.Radius,
        };
        var visual = new Node3D { Name = "Visual" };
        item.AddChild(visual);
        item.Visual = visual;
        // grabbable trash skips the ink outline (see Toon.NoOutline)
        foreach (var part in v.Parts)
        {
            var mi = new MeshInstance3D { Mesh = part.Mesh, MaterialOverride = part.Material, Transform = part.Local };
            Toon.NoOutline(mi);
            visual.AddChild(mi);
        }
        item.AddChild(new CollisionShape3D { Name = "Collision", Shape = v.Shape });
        return item;
    }

    // ================================================================== variants

    public static List<TrashVariant> BuildVariants(TrashKind kind, RandomNumberGenerator rng)
    {
        var list = new List<TrashVariant>();
        var info = TrashCatalog.Get(kind);
        bool custom = !string.IsNullOrEmpty(info.ScenePath) && ResourceLoader.Exists(info.ScenePath);
        int count = custom ? 1 : VariantsPerKind + (kind == TrashKind.SodaCan ? 4 : 0);
        for (int i = 0; i < count; i++)
        {
            var v = new TrashVariant { Kind = kind, Index = i };
            // Build the full-detail look, then rewind the RNG and build the same item
            // again in low poly (same colours, same crumple) for far-away rendering.
            ulong state = rng.State;
            _low = false;
            Build(kind, v, rng, i);
            ulong after = rng.State;
            rng.State = state;
            _low = true;
            var lo = new TrashVariant { Kind = kind, Index = i };
            Build(kind, lo, rng, i);
            _low = false;
            rng.State = after;

            if (custom)
            {
                ApplyCustomScene(v, info.ScenePath);
                v.DormantParts.AddRange(v.Parts);
            }
            else v.DormantParts.Add(Merge(lo.Parts));
            list.Add(v);
        }
        return list;
    }

    static void Build(TrashKind kind, TrashVariant v, RandomNumberGenerator rng, int i)
    {
        switch (kind)
        {
            case TrashKind.StyrofoamCup: Cup(v, rng); break;
            case TrashKind.SodaCan: Can(v, rng, i); break;
            case TrashKind.PlasticBottle: Bottle(v, rng); break;
            case TrashKind.PlasticBag: Bag(v, rng, i); break;
            case TrashKind.SnackWrapper: Wrapper(v, rng, i); break;
            case TrashKind.GlassBottle: GlassBottle(v, rng, i); break;
            case TrashKind.JuiceBox: JuiceBox(v, rng, i); break;
            case TrashKind.PizzaBox: PizzaBox(v, rng); break;
            case TrashKind.Newspaper: Newspaper(v, rng); break;
            case TrashKind.TakeoutBox: TakeoutBox(v, rng); break;
            default: CardboardBox(v, rng); break;
        }
    }

    /// <summary>
    /// Bakes every part (and its material colour) into one vertex-coloured mesh, so a
    /// dormant item is a single MultiMesh instance with a single draw.
    /// </summary>
    static TrashPart Merge(List<TrashPart> parts)
    {
        var verts = new List<Vector3>();
        var normals = new List<Vector3>();
        var colors = new List<Color>();
        var indices = new List<int>();
        float shine = 0f;

        foreach (var part in parts)
        {
            var tint = Colors.White;
            if (part.Material is ShaderMaterial sm)
            {
                var a = sm.GetShaderParameter("albedo");
                if (a.VariantType == Variant.Type.Color) tint = a.AsColor();
                var sh = sm.GetShaderParameter("shine");
                if (sh.VariantType == Variant.Type.Float) shine = Mathf.Max(shine, sh.AsSingle());
            }
            var nb = part.Local.Basis.Inverse().Transposed();
            for (int surf = 0; surf < part.Mesh.GetSurfaceCount(); surf++)
            {
                var arr = part.Mesh.SurfaceGetArrays(surf);
                var pv = arr[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                var pnV = arr[(int)Mesh.ArrayType.Normal];
                var pcV = arr[(int)Mesh.ArrayType.Color];
                var piV = arr[(int)Mesh.ArrayType.Index];
                var pn = pnV.VariantType == Variant.Type.Nil ? null : pnV.AsVector3Array();
                var pc = pcV.VariantType == Variant.Type.Nil ? null : pcV.AsColorArray();
                int b = verts.Count;
                for (int k = 0; k < pv.Length; k++)
                {
                    verts.Add(part.Local * pv[k]);
                    normals.Add(pn != null && k < pn.Length ? (nb * pn[k]).Normalized() : Vector3.Up);
                    colors.Add(pc != null && k < pc.Length ? tint * pc[k] : tint);
                }
                if (piV.VariantType == Variant.Type.Nil)
                    for (int k = 0; k < pv.Length; k++) indices.Add(b + k);
                else
                    foreach (var ix in piV.AsInt32Array()) indices.Add(b + ix);
            }
        }

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = normals.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = colors.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = indices.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return new TrashPart { Mesh = mesh, Material = Toon.VertexColored(shine) };
    }

    /// <summary>Swap the placeholder meshes for the meshes in your scene.</summary>
    static void ApplyCustomScene(TrashVariant v, string path)
    {
        var root = GD.Load<PackedScene>(path).Instantiate<Node3D>();
        v.Parts.Clear();
        var aabb = new Aabb();
        bool first = true;
        Shape3D shape = null;

        void Walk(Node n, Transform3D xf)
        {
            foreach (var c in n.GetChildren())
            {
                var cxf = c is Node3D n3 ? xf * n3.Transform : xf;
                if (c is MeshInstance3D mi && mi.Mesh != null)
                {
                    v.Parts.Add(new TrashPart { Mesh = mi.Mesh, Material = mi.MaterialOverride, Local = cxf });
                    var box = cxf * mi.Mesh.GetAabb();
                    aabb = first ? box : aabb.Merge(box);
                    first = false;
                }
                if (c is CollisionShape3D cs && c.Name == "Collision") shape = cs.Shape;
                Walk(c, cxf);
            }
        }
        Walk(root, Transform3D.Identity);
        root.Free();

        if (shape != null)
        {
            v.Shape = shape;
            v.Poses.Clear();
            v.Pose(Basis.Identity, -aabb.Position.Y, Mathf.Max(aabb.Size.X, aabb.Size.Z) * 0.5f);
        }
    }

    static Color Jitter(Color c, RandomNumberGenerator rng, float amt = 0.05f)
        => new(c.R + rng.RandfRange(-amt, amt), c.G + rng.RandfRange(-amt, amt), c.B + rng.RandfRange(-amt, amt));

    static Color Pick(Color[] arr, RandomNumberGenerator rng) => arr[rng.RandiRange(0, arr.Length - 1)];

    static int Seed(RandomNumberGenerator rng) => (int)rng.Randi();

    // ================================================================== styrofoam cup

    static void Cup(TrashVariant v, RandomNumberGenerator rng)
    {
        const float h = 0.11f;
        v.GripPoint = new Vector3(0, h * 0.32f, 0);
        v.Radius = 0.045f;
        var src = new CylinderMesh { TopRadius = 0.045f, BottomRadius = 0.031f, Height = h, RadialSegments = Seg(14), Rings = Ring(3) };
        var white = new Color("fbf6ec");
        v.Add(ProcMesh.Crumple(src, Seed(rng), rng.RandfRange(0.002f, 0.008f), 0.25f, Vector3.One,
            p => p.Y > h * 0.5f - 0.012f ? new Color("efe6d6") : white), Toon.VertexColored());
        if (rng.Randf() < 0.5f)
        {
            var lid = new CylinderMesh { TopRadius = 0.04f, BottomRadius = 0.047f, Height = 0.012f, RadialSegments = Seg(14), Rings = Ring(1) };
            v.Add(ProcMesh.Faceted(lid), Toon.Mat(new Color("f2ece0")), new Vector3(0, h * 0.5f + 0.006f, 0));
            v.Add(new CylinderMesh { TopRadius = 0.004f, BottomRadius = 0.004f, Height = 0.09f, RadialSegments = Seg(6), Rings = Ring(1) },
                Toon.Mat(Pick(Palette.Awnings, rng)), new Vector3(0.01f, h * 0.5f + 0.04f, 0), new Vector3(0, 0, -12));
        }
        v.Shape = new CylinderShape3D { Radius = 0.04f, Height = h };
        v.Pose(TrashVariant.OnSideX, 0.04f, 0.06f, 0.7f);
        v.Pose(TrashVariant.Upright, h * 0.5f, 0.045f, 0.3f);
    }

    // ================================================================== soda can

    static readonly Color[] CanColors =
    {
        new("d9372b"), new("2f8f83"), new("f08a24"), new("4a6fc4"), new("7a46a8"), new("3f9a49"), new("e8c33a"),
        new("e86fa0"), new("2b2a33"), new("8fc1d9"),
    };

    static void Can(TrashVariant v, RandomNumberGenerator rng, int i)
    {
        const float h = 0.122f, r = 0.033f;
        float crush = rng.RandfRange(0.45f, 0.95f);
        float hh = h * crush;
        v.GripPoint = new Vector3(0, hh * 0.25f, 0);
        v.Radius = r;
        var body = CanColors[i % CanColors.Length];
        var stripe = rng.Randf() < 0.5f ? new Color("f7efe2") : new Color("2b2a33");
        var silver = new Color("cfd3d6");
        var src = new CylinderMesh { TopRadius = r, BottomRadius = r, Height = h, RadialSegments = Seg(16), Rings = Ring(6) };
        float twist = rng.RandfRange(-0.6f, 0.6f);
        float pinch = rng.RandfRange(0.7f, 1.0f);
        v.Add(ProcMesh.Crumple(src, Seed(rng), 0.006f + (1 - crush) * 0.012f, 0.3f,
            new Vector3(1f, crush, pinch),
            p =>
            {
                if (Mathf.Abs(p.Y) > h * 0.5f - 0.01f) return silver;
                if (p.Y > -0.012f && p.Y < 0.008f) return stripe;
                return body;
            },
            q =>
            {
                float a = q.Y * twist * 20f;
                float bulge = 1f + (1f - crush) * 0.6f * Mathf.Cos(q.Y / (hh * 0.5f) * Mathf.Pi * 0.5f);
                var rot = new Vector3(q.X * Mathf.Cos(a) - q.Z * Mathf.Sin(a), q.Y, q.X * Mathf.Sin(a) + q.Z * Mathf.Cos(a));
                return new Vector3(rot.X * bulge, rot.Y, rot.Z * bulge);
            }), Toon.VertexColored(shine: 0.9f));
        float sh = Mathf.Max(hh, 0.05f);
        v.Shape = new CylinderShape3D { Radius = r * 1.05f, Height = sh };
        v.Pose(TrashVariant.OnSideX, r * 1.05f, sh * 0.5f, 0.65f);
        v.Pose(TrashVariant.Upright, sh * 0.5f, r, 0.35f);
    }

    // ================================================================== plastic bottle

    static void Bottle(TrashVariant v, RandomNumberGenerator rng)
    {
        const float bodyH = 0.17f, r = 0.033f;
        v.GripPoint = new Vector3(0, bodyH * 0.55f, 0);
        v.Radius = r;
        var plastic = Jitter(new Color("bfe3e6"), rng, 0.04f);
        var label = Pick(Palette.Awnings, rng);
        var src = new CylinderMesh { TopRadius = r * 0.92f, BottomRadius = r, Height = bodyH, RadialSegments = Seg(12), Rings = Ring(5) };
        v.Add(ProcMesh.Crumple(src, Seed(rng), rng.RandfRange(0.003f, 0.009f), 0.3f, Vector3.One,
            p => p.Y > -0.03f && p.Y < 0.03f ? label : plastic), Toon.VertexColored(shine: 0.6f));
        var shoulder = new CylinderMesh { TopRadius = 0.013f, BottomRadius = r * 0.92f, Height = 0.04f, RadialSegments = Seg(12), Rings = Ring(1) };
        v.Add(ProcMesh.Faceted(shoulder), Toon.Mat(plastic, 0.6f), new Vector3(0, bodyH * 0.5f + 0.02f, 0));
        v.Add(new CylinderMesh { TopRadius = 0.014f, BottomRadius = 0.014f, Height = 0.018f, RadialSegments = Seg(10), Rings = Ring(1) },
            Toon.Mat(new Color("3a6fc2")), new Vector3(0, bodyH * 0.5f + 0.049f, 0));
        v.Shape = new CylinderShape3D { Radius = r, Height = bodyH + 0.06f };
        v.Pose(TrashVariant.OnSideX, r, 0.12f, 0.9f);
        v.Pose(TrashVariant.Upright, (bodyH + 0.06f) * 0.5f, r, 0.1f);
    }

    // ================================================================== plastic bag

    static readonly Color[] BagColors = { new("f7f3ea"), new("f7f3ea"), new("f1d9e0"), new("dbe8d0"), new("f3e2b3"), new("cfe0ef") };

    static void Bag(TrashVariant v, RandomNumberGenerator rng, int i)
    {
        v.GripPoint = new Vector3(0, 0.02f, 0.05f);
        v.Radius = 0.1f;
        var c = BagColors[i % BagColors.Length];
        var src = new SphereMesh { Radius = 0.12f, Height = 0.2f, RadialSegments = Seg(10), Rings = Ring(6) };
        v.Add(ProcMesh.Crumple(src, Seed(rng), 0.035f, 0.12f, new Vector3(1f, 0.45f, 0.85f)), Toon.Mat(c, rim: 0.35f));
        var handle = new TorusMesh { InnerRadius = 0.018f, OuterRadius = 0.03f, Rings = Ring(8), RingSegments = Seg(6) };
        v.Add(handle, Toon.Mat(c), new Vector3(-0.03f, 0.04f, 0.1f), new Vector3(70, 0, 15));
        v.Add(handle, Toon.Mat(c), new Vector3(0.03f, 0.04f, 0.1f), new Vector3(70, 0, -15));
        v.Shape = new BoxShape3D { Size = new Vector3(0.22f, 0.07f, 0.2f) };
        v.Pose(Basis.Identity, 0.035f, 0.13f);
    }

    // ================================================================== snack wrapper

    static readonly Color[] WrapperColors = { new("e8573f"), new("f2b53a"), new("5a8fd6"), new("e86fa0"), new("53a86c"), new("8a5aa8") };

    static void Wrapper(TrashVariant v, RandomNumberGenerator rng, int i)
    {
        v.GripPoint = new Vector3(0.05f, 0, 0);
        v.Radius = 0.07f;
        var c = WrapperColors[i % WrapperColors.Length];
        var accent = new Color("f7efe2");
        var src = new BoxMesh { Size = new Vector3(0.15f, 0.025f, 0.1f), SubdivideWidth = Sub(5), SubdivideDepth = Sub(3), SubdivideHeight = Sub(1) };
        v.Add(ProcMesh.Crumple(src, Seed(rng), 0.014f, 0.2f, Vector3.One,
            p => Mathf.Abs(p.X) > 0.06f ? new Color("c9ccd1") : (Mathf.Abs(p.Z) < 0.015f ? accent : c)), Toon.VertexColored(shine: 0.4f));
        v.Shape = new BoxShape3D { Size = new Vector3(0.15f, 0.03f, 0.1f) };
        v.Pose(Basis.Identity, 0.015f, 0.09f);
    }

    // ================================================================== glass bottle

    static readonly Color[] GlassColors = { new("4f8a4a"), new("8a5a2b"), new("9cc9b8"), new("4f8a4a"), new("6b3f22"), new("b7d9c9") };

    static void GlassBottle(TrashVariant v, RandomNumberGenerator rng, int i)
    {
        const float r = 0.034f;
        v.GripPoint = new Vector3(0, 0.09f, 0);
        v.Radius = r;
        var glass = GlassColors[i % GlassColors.Length];
        var mat = Toon.Mat(glass, shine: 1.2f, rim: 0.4f);
        v.Add(ProcMesh.Faceted(new CylinderMesh { TopRadius = r, BottomRadius = r, Height = 0.18f, RadialSegments = Seg(12), Rings = Ring(1) }), mat, new Vector3(0, -0.04f, 0));
        v.Add(ProcMesh.Faceted(new CylinderMesh { TopRadius = 0.013f, BottomRadius = r, Height = 0.04f, RadialSegments = Seg(12), Rings = Ring(1) }), mat, new Vector3(0, 0.07f, 0));
        v.Add(ProcMesh.Faceted(new CylinderMesh { TopRadius = 0.012f, BottomRadius = 0.013f, Height = 0.05f, RadialSegments = Seg(10), Rings = Ring(1) }), mat, new Vector3(0, 0.115f, 0));
        if (rng.Randf() < 0.6f)
            v.Add(ProcMesh.Faceted(new BoxMesh { Size = new Vector3(0.071f, 0.06f, 0.071f) }), Toon.Mat(Pick(Palette.Trims, rng)), new Vector3(0, -0.05f, 0));
        v.Shape = new CylinderShape3D { Radius = r, Height = 0.28f };
        v.Pose(TrashVariant.OnSideX, r, 0.14f);
    }

    // ================================================================== juice box

    static void JuiceBox(TrashVariant v, RandomNumberGenerator rng, int i)
    {
        var size = new Vector3(0.06f, 0.1f, 0.04f);
        v.GripPoint = new Vector3(0, 0.02f, 0);
        v.Radius = 0.03f;
        var c = Pick(WrapperColors, rng);
        var src = new BoxMesh { Size = size, SubdivideHeight = Sub(2), SubdivideWidth = Sub(1), SubdivideDepth = Sub(1) };
        v.Add(ProcMesh.Crumple(src, Seed(rng), 0.004f, 0.3f, Vector3.One,
            p => p.Y > 0.03f ? new Color("f7efe2") : (p.Y < -0.01f && p.Y > -0.03f ? new Color("f2c14e") : c)), Toon.VertexColored());
        v.Add(new CylinderMesh { TopRadius = 0.003f, BottomRadius = 0.003f, Height = 0.06f, RadialSegments = Seg(5), Rings = Ring(1) },
            Toon.Mat(new Color("f7efe2")), new Vector3(0.015f, 0.065f, 0), new Vector3(0, 0, -20));
        v.Shape = new BoxShape3D { Size = size };
        v.Pose(TrashVariant.OnSideX, 0.02f, 0.06f, 0.6f);
        v.Pose(TrashVariant.Upright, 0.05f, 0.035f, 0.2f);
        v.Pose(TrashVariant.OnSideZ, 0.03f, 0.06f, 0.2f);
    }

    // ================================================================== pizza box

    static void PizzaBox(TrashVariant v, RandomNumberGenerator rng)
    {
        var size = new Vector3(0.32f, 0.04f, 0.32f);
        v.GripPoint = new Vector3(0.13f, 0, 0);
        v.Radius = 0.03f;
        var card = Jitter(new Color("d9b48a"), rng, 0.03f);
        var print = Pick(new[] { new Color("d9483b"), new Color("3f7f6e"), new Color("2b2a33") }, rng);
        var src = new BoxMesh { Size = size, SubdivideWidth = Sub(4), SubdivideDepth = Sub(4), SubdivideHeight = Sub(1) };
        v.Add(ProcMesh.Crumple(src, Seed(rng), 0.007f, 0.15f, Vector3.One,
            p => p.Y > 0.015f && p.X * p.X + p.Z * p.Z < 0.007f ? print : card), Toon.VertexColored());
        v.Shape = new BoxShape3D { Size = size };
        v.Pose(Basis.Identity, 0.02f, 0.2f);
    }

    // ================================================================== newspaper

    static void Newspaper(TrashVariant v, RandomNumberGenerator rng)
    {
        v.GripPoint = new Vector3(0, 0.03f, 0);
        v.Radius = 0.06f;
        var paper = new Color("e9e4d8");
        var ink = new Color("8f8a82");
        var noise = new FastNoiseLite { Seed = Seed(rng), Frequency = 0.9f };
        var src = new SphereMesh { Radius = 0.07f, Height = 0.12f, RadialSegments = Seg(9), Rings = Ring(6) };
        v.Add(ProcMesh.Crumple(src, Seed(rng), 0.025f, 0.2f, new Vector3(1.1f, 0.8f, 0.9f),
            p => noise.GetNoise3D(p.X * 100, p.Y * 100, p.Z * 100) > 0.25f ? ink : paper), Toon.VertexColored());
        v.Shape = new SphereShape3D { Radius = 0.06f };
        v.Pose(Basis.Identity, 0.05f, 0.07f);
    }

    // ================================================================== takeout box

    static void TakeoutBox(TrashVariant v, RandomNumberGenerator rng)
    {
        var size = new Vector3(0.15f, 0.07f, 0.12f);
        v.GripPoint = new Vector3(0, 0.02f, 0);
        v.Radius = 0.06f;
        var src = new BoxMesh { Size = size, SubdivideWidth = Sub(2), SubdivideHeight = Sub(1), SubdivideDepth = Sub(2) };
        v.Add(ProcMesh.Crumple(src, Seed(rng), 0.006f, 0.25f, new Vector3(1, 1, 1),
            p => Mathf.Abs(p.Y) < 0.006f ? new Color("e6dccb") : new Color("fbf6ec")), Toon.VertexColored());
        v.Shape = new BoxShape3D { Size = size };
        v.Pose(Basis.Identity, 0.035f, 0.09f, 0.8f);
        v.Pose(new Basis(Vector3.Back, Mathf.Pi), 0.035f, 0.09f, 0.2f); // upside down
    }

    // ================================================================== cardboard box

    static void CardboardBox(TrashVariant v, RandomNumberGenerator rng)
    {
        var size = new Vector3(rng.RandfRange(0.26f, 0.38f), rng.RandfRange(0.18f, 0.26f), rng.RandfRange(0.22f, 0.3f));
        v.GripPoint = new Vector3(0, size.Y * 0.3f, 0);
        v.Radius = 0.04f;
        var card = Jitter(new Color("c99a66"), rng, 0.03f);
        var tape = new Color("e8d3a8");
        var src = new BoxMesh { Size = size, SubdivideWidth = Sub(2), SubdivideHeight = Sub(2), SubdivideDepth = Sub(2) };
        v.Add(ProcMesh.Crumple(src, Seed(rng), 0.012f, 0.1f, Vector3.One,
            p => Mathf.Abs(p.X) < 0.03f && p.Y > size.Y * 0.3f ? tape : card), Toon.VertexColored());
        v.Shape = new BoxShape3D { Size = size };
        float fp = Mathf.Max(size.X, size.Z) * 0.55f;
        v.Pose(Basis.Identity, size.Y * 0.5f, fp, 0.6f);
        v.Pose(TrashVariant.OnSideZ, size.X * 0.5f, Mathf.Max(size.Y, size.Z) * 0.55f, 0.4f);
    }
}
