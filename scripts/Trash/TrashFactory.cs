using Godot;

namespace CozyTrash;

/// <summary>
/// Builds TrashItem bodies. Uses your model from TrashInfo.ScenePath when it exists,
/// otherwise a procedural cel-shaded placeholder.
/// </summary>
public static class TrashFactory
{
    public static TrashItem Create(TrashKind kind, RandomNumberGenerator rng)
    {
        var info = TrashCatalog.Get(kind);
        var item = new TrashItem
        {
            Name = kind.ToString(),
            Kind = kind,
            Mass = info.Mass,
            LinearDamp = info.LinearDamp,
            AngularDamp = info.AngularDamp,
            PhysicsMaterialOverride = new PhysicsMaterial { Bounce = info.Bounce, Friction = info.Friction },
        };

        var visual = new Node3D { Name = "Visual" };
        item.AddChild(visual);
        item.Visual = visual;

        Shape3D shape = null;
        if (!string.IsNullOrEmpty(info.ScenePath) && ResourceLoader.Exists(info.ScenePath))
            shape = AttachCustomScene(info.ScenePath, visual, item);

        var placeholderShape = kind switch
        {
            TrashKind.StyrofoamCup => BuildCup(visual, item, rng, shape == null),
            TrashKind.SodaCan => BuildCan(visual, item, rng, shape == null),
            TrashKind.PlasticBottle => BuildBottle(visual, item, rng, shape == null),
            TrashKind.PlasticBag => BuildBag(visual, item, rng, shape == null),
            _ => BuildWrapper(visual, item, rng, shape == null),
        };

        item.AddChild(new CollisionShape3D { Name = "Collision", Shape = shape ?? placeholderShape });
        return item;
    }

    static Shape3D AttachCustomScene(string path, Node3D visual, TrashItem item)
    {
        var scene = GD.Load<PackedScene>(path);
        var inst = scene.Instantiate<Node3D>();
        visual.AddChild(inst);
        if (inst.GetNodeOrNull<CollisionShape3D>("Collision") is { } col)
        {
            var s = col.Shape;
            col.QueueFree();
            return s;
        }
        return null;
    }

    static Color Jitter(Color c, RandomNumberGenerator rng, float amt = 0.05f)
        => new(c.R + rng.RandfRange(-amt, amt), c.G + rng.RandfRange(-amt, amt), c.B + rng.RandfRange(-amt, amt));

    // --------------------------------------------------------------- styrofoam cup

    static Shape3D BuildCup(Node3D v, TrashItem item, RandomNumberGenerator rng, bool visuals)
    {
        const float h = 0.11f;
        item.GripPoint = new Vector3(0, h * 0.32f, 0);
        item.Radius = 0.045f;
        if (visuals)
        {
            var src = new CylinderMesh { TopRadius = 0.045f, BottomRadius = 0.031f, Height = h, RadialSegments = 14, Rings = 3 };
            var white = new Color("fbf6ec");
            var mesh = ProcMesh.Crumple(src, (int)rng.Randi(), rng.RandfRange(0.002f, 0.008f), 0.25f, Vector3.One,
                p => p.Y > h * 0.5f - 0.012f ? new Color("efe6d6") : white);
            ProcMesh.Instance(mesh, Toon.VertexColored(), v);

            // Sometimes it still has a lid and a straw.
            if (rng.Randf() < 0.5f)
            {
                var lid = new CylinderMesh { TopRadius = 0.04f, BottomRadius = 0.047f, Height = 0.012f, RadialSegments = 14, Rings = 1 };
                ProcMesh.Instance(ProcMesh.Faceted(lid), Toon.Mat(new Color("f2ece0")), v, new Vector3(0, h * 0.5f + 0.006f, 0));
                var straw = ProcMesh.Instance(new CylinderMesh { TopRadius = 0.004f, BottomRadius = 0.004f, Height = 0.09f, RadialSegments = 6, Rings = 1 },
                    Toon.Mat(Palette.Awnings[rng.RandiRange(0, Palette.Awnings.Length - 1)]), v, new Vector3(0.01f, h * 0.5f + 0.04f, 0));
                straw.RotationDegrees = new Vector3(0, 0, -12);
            }
        }
        return new CylinderShape3D { Radius = 0.04f, Height = h };
    }

    // --------------------------------------------------------------- soda can

    static readonly Color[] CanColors =
    {
        new("d9372b"), new("2f8f83"), new("f08a24"), new("4a6fc4"), new("7a46a8"), new("3f9a49"), new("e8c33a"),
    };

    static Shape3D BuildCan(Node3D v, TrashItem item, RandomNumberGenerator rng, bool visuals)
    {
        const float h = 0.122f, r = 0.033f;
        float crush = rng.RandfRange(0.45f, 0.9f); // 1 = pristine, lower = stomped flat
        float hh = h * crush;
        item.GripPoint = new Vector3(0, hh * 0.25f, 0);
        item.Radius = r;
        if (visuals)
        {
            var body = CanColors[rng.RandiRange(0, CanColors.Length - 1)];
            var stripe = rng.Randf() < 0.5f ? new Color("f7efe2") : new Color("2b2a33");
            var silver = new Color("cfd3d6");
            var src = new CylinderMesh { TopRadius = r, BottomRadius = r, Height = h, RadialSegments = 16, Rings = 6 };
            float twist = rng.RandfRange(-0.6f, 0.6f);
            float pinch = rng.RandfRange(0.7f, 1.0f);
            var mesh = ProcMesh.Crumple(src, (int)rng.Randi(), 0.006f + (1 - crush) * 0.012f, 0.3f,
                new Vector3(1f, crush, pinch),
                p =>
                {
                    float y = p.Y;
                    if (Mathf.Abs(y) > h * 0.5f - 0.01f) return silver;
                    if (y > -0.012f && y < 0.008f) return stripe;
                    return body;
                },
                q =>
                {
                    // concertina crease + a twist so every can is squashed differently
                    float a = q.Y * twist * 20f;
                    float bulge = 1f + (1f - crush) * 0.6f * Mathf.Cos(q.Y / (hh * 0.5f) * Mathf.Pi * 0.5f);
                    var rot = new Vector3(q.X * Mathf.Cos(a) - q.Z * Mathf.Sin(a), q.Y, q.X * Mathf.Sin(a) + q.Z * Mathf.Cos(a));
                    return new Vector3(rot.X * bulge, rot.Y, rot.Z * bulge);
                });
            ProcMesh.Instance(mesh, Toon.VertexColored(shine: 0.9f), v);
        }
        return new CylinderShape3D { Radius = r * 1.05f, Height = Mathf.Max(hh, 0.05f) };
    }

    // --------------------------------------------------------------- plastic bottle

    static Shape3D BuildBottle(Node3D v, TrashItem item, RandomNumberGenerator rng, bool visuals)
    {
        const float bodyH = 0.17f, r = 0.033f;
        item.GripPoint = new Vector3(0, bodyH * 0.55f, 0);
        item.Radius = r;
        if (visuals)
        {
            var plastic = Jitter(new Color("bfe3e6"), rng, 0.04f);
            var label = Palette.Awnings[rng.RandiRange(0, Palette.Awnings.Length - 1)];
            var src = new CylinderMesh { TopRadius = r * 0.92f, BottomRadius = r, Height = bodyH, RadialSegments = 12, Rings = 5 };
            var mesh = ProcMesh.Crumple(src, (int)rng.Randi(), rng.RandfRange(0.003f, 0.009f), 0.3f, Vector3.One,
                p => p.Y > -0.03f && p.Y < 0.03f ? label : plastic);
            ProcMesh.Instance(mesh, Toon.VertexColored(shine: 0.6f), v);
            var shoulder = new CylinderMesh { TopRadius = 0.013f, BottomRadius = r * 0.92f, Height = 0.04f, RadialSegments = 12, Rings = 1 };
            ProcMesh.Instance(ProcMesh.Faceted(shoulder), Toon.Mat(plastic, 0.6f), v, new Vector3(0, bodyH * 0.5f + 0.02f, 0));
            var cap = new CylinderMesh { TopRadius = 0.014f, BottomRadius = 0.014f, Height = 0.018f, RadialSegments = 10, Rings = 1 };
            ProcMesh.Instance(cap, Toon.Mat(new Color("3a6fc2")), v, new Vector3(0, bodyH * 0.5f + 0.049f, 0));
        }
        return new CylinderShape3D { Radius = r, Height = bodyH + 0.06f };
    }

    // --------------------------------------------------------------- plastic bag

    static readonly Color[] BagColors = { new("f7f3ea"), new("f7f3ea"), new("f1d9e0"), new("dbe8d0"), new("f3e2b3"), new("cfe0ef") };

    static Shape3D BuildBag(Node3D v, TrashItem item, RandomNumberGenerator rng, bool visuals)
    {
        item.GripPoint = new Vector3(0, 0.02f, 0.05f);
        item.Radius = 0.1f;
        if (visuals)
        {
            var c = BagColors[rng.RandiRange(0, BagColors.Length - 1)];
            var src = new SphereMesh { Radius = 0.12f, Height = 0.2f, RadialSegments = 10, Rings = 6 };
            var mesh = ProcMesh.Crumple(src, (int)rng.Randi(), 0.035f, 0.12f, new Vector3(1f, 0.45f, 0.85f));
            ProcMesh.Instance(mesh, Toon.Mat(c, rim: 0.35f), v);
            // little handle loops
            var handle = new TorusMesh { InnerRadius = 0.018f, OuterRadius = 0.03f, Rings = 8, RingSegments = 6 };
            var h1 = ProcMesh.Instance(handle, Toon.Mat(c), v, new Vector3(-0.03f, 0.04f, 0.1f));
            h1.RotationDegrees = new Vector3(70, 0, 15);
            var h2 = ProcMesh.Instance(handle, Toon.Mat(c), v, new Vector3(0.03f, 0.04f, 0.1f));
            h2.RotationDegrees = new Vector3(70, 0, -15);
        }
        return new BoxShape3D { Size = new Vector3(0.22f, 0.07f, 0.2f) };
    }

    // --------------------------------------------------------------- snack wrapper

    static readonly Color[] WrapperColors = { new("e8573f"), new("f2b53a"), new("5a8fd6"), new("e86fa0"), new("53a86c") };

    static Shape3D BuildWrapper(Node3D v, TrashItem item, RandomNumberGenerator rng, bool visuals)
    {
        item.GripPoint = new Vector3(0.05f, 0, 0);
        item.Radius = 0.07f;
        if (visuals)
        {
            var c = WrapperColors[rng.RandiRange(0, WrapperColors.Length - 1)];
            var accent = new Color("f7efe2");
            var src = new BoxMesh { Size = new Vector3(0.15f, 0.025f, 0.1f), SubdivideWidth = 5, SubdivideDepth = 3, SubdivideHeight = 1 };
            var mesh = ProcMesh.Crumple(src, (int)rng.Randi(), 0.014f, 0.2f, Vector3.One,
                p => Mathf.Abs(p.X) > 0.06f ? new Color("c9ccd1") : (Mathf.Abs(p.Z) < 0.015f ? accent : c));
            ProcMesh.Instance(mesh, Toon.VertexColored(shine: 0.4f), v);
        }
        return new BoxShape3D { Size = new Vector3(0.15f, 0.03f, 0.1f) };
    }
}
