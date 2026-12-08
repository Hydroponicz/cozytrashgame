using System.Collections.Generic;
using Godot;

namespace CozyTrash;

/// <summary>
/// Builds the placeholder neighbourhood: a little park with a fountain in the middle,
/// a ring road closed off for a street festival (hence no traffic), shops and
/// apartments all around, and four side streets that end in barricades.
///
/// The block is built as four identical "sides" rotated 90° apart. In a side's local
/// frame, X (called t) runs along the street and +Z (called d) points away from the park.
///   park grass |d| &lt; 12 · park sidewalk 12–15 · road 15–23 · outer sidewalk 23–26
///   buildings 26+ · side street |t| &lt; 7 running out to d = 56.
/// </summary>
public sealed class CityBuilder
{
    public enum Face { NegZ, PosZ, NegX, PosX }

    public List<SpawnArea> SpawnAreas { get; } = new();
    public Vector3 PlayerSpawn { get; } = new(0f, 0.3f, 10.5f);
    public Vector3 StationPosition { get; } = new(-6.8f, 0.11f, 6.8f);

    readonly Node3D _root;
    readonly RandomNumberGenerator _rng = new();
    readonly List<Transform3D> _frames = new(), _panesDark = new(), _panesLit = new(), _ropes = new();
    readonly List<(Transform3D xf, Color c)> _flags = new();
    readonly List<Vector3> _treeSpots = new();
    Transform3D _sideXf = Transform3D.Identity;

    static readonly string[] ShopNames =
    {
        "BAKERY", "BOOKS", "CAFE", "FLOWERS", "RECORDS", "NOODLES", "LAUNDRY", "TEA HOUSE",
        "HARDWARE", "DELI", "PLANTS", "YARN & CO", "BIKES", "PIZZA", "VINTAGE", "GROCER",
    };

    public CityBuilder(Node3D root, ulong seed)
    {
        _root = root;
        _rng.Seed = seed;
    }

    public void Build()
    {
        var city = new Node3D { Name = "City" };
        _root.AddChild(city);

        Ground(city);
        Plaza(city);
        for (int side = 0; side < 4; side++)
        {
            var s = new Node3D { Name = $"Side{side}", RotationDegrees = new Vector3(0, side * 90, 0) };
            city.AddChild(s);
            _sideXf = s.Transform;
            BuildSide(s, side);
        }
        BuildMultiMeshes(city);
        Bounds(city);
    }

    // ================================================================== helpers

    MeshInstance3D Box(Node3D parent, Vector3 center, Vector3 size, Color c, bool collide = false,
        float shine = 0f, bool shadows = true, Vector3? rotDeg = null, float emission = 0f)
    {
        var mi = ProcMesh.Instance(new BoxMesh { Size = size }, Toon.Mat(c, shine, emission: emission), parent, center, shadows);
        if (rotDeg.HasValue) mi.RotationDegrees = rotDeg.Value;
        if (collide) Static(parent, center, new BoxShape3D { Size = size }, rotDeg ?? Vector3.Zero);
        return mi;
    }

    MeshInstance3D Cyl(Node3D parent, Vector3 center, float rTop, float rBottom, float h, Color c,
        bool collide = false, int segments = 12, float shine = 0f, float emission = 0f)
    {
        var mesh = new CylinderMesh { TopRadius = rTop, BottomRadius = rBottom, Height = h, RadialSegments = segments, Rings = 1 };
        var mi = ProcMesh.Instance(ProcMesh.Faceted(mesh), Toon.Mat(c, shine, emission: emission), parent, center);
        if (collide) Static(parent, center, new CylinderShape3D { Radius = Mathf.Max(rTop, rBottom), Height = h }, Vector3.Zero);
        return mi;
    }

    static void Static(Node3D parent, Vector3 pos, Shape3D shape, Vector3 rotDeg)
    {
        var sb = new StaticBody3D { CollisionLayer = Layers.World, CollisionMask = 0, Position = pos, RotationDegrees = rotDeg };
        sb.AddChild(new CollisionShape3D { Shape = shape });
        parent.AddChild(sb);
    }

    void Spawn(Vector3 localCenter, Vector2 halfSize, float weight)
        => SpawnAreas.Add(new SpawnArea(_sideXf * new Transform3D(Basis.Identity, localCenter), halfSize, weight));

    Color Pick(Color[] arr) => arr[_rng.RandiRange(0, arr.Length - 1)];

    // ================================================================== ground & park

    void Ground(Node3D city)
    {
        Box(city, new Vector3(0, -0.5f, 0), new Vector3(300, 1, 300), Palette.Asphalt, collide: true, shadows: false);
        Box(city, new Vector3(0, 0.055f, 0), new Vector3(24, 0.11f, 24), Palette.Grass, collide: true, shadows: false);
    }

    void Plaza(Node3D city)
    {
        // round stone plaza + fountain
        Cyl(city, new Vector3(0, 0.115f, 0), 5f, 5f, 0.012f, Palette.PathStone, segments: 28);
        Cyl(city, new Vector3(0, 0.38f, 0), 2.9f, 3.0f, 0.55f, new Color("d8c3a5"), collide: true, segments: 20);
        Cyl(city, new Vector3(0, 0.6f, 0), 2.55f, 2.55f, 0.06f, Palette.Water, segments: 20, emission: 0.15f);
        Cyl(city, new Vector3(0, 1.3f, 0), 0.3f, 0.4f, 1.6f, new Color("cbb495"), segments: 10);
        Cyl(city, new Vector3(0, 2.15f, 0), 1.0f, 0.45f, 0.3f, new Color("d8c3a5"), segments: 14);
        Cyl(city, new Vector3(0, 2.31f, 0), 0.9f, 0.9f, 0.03f, Palette.Water, segments: 14, emission: 0.15f);

        var spray = new CpuParticles3D
        {
            Name = "FountainSpray",
            Position = new Vector3(0, 2.35f, 0),
            Amount = 70,
            Lifetime = 1.3f,
            Mesh = new SphereMesh
            {
                Radius = 0.04f, Height = 0.08f, RadialSegments = 4, Rings = 2,
                Material = Toon.Mat(new Color("dff3f2"), emission: 0.3f),
            },
            Direction = Vector3.Up,
            Spread = 28f,
            InitialVelocityMin = 2.6f,
            InitialVelocityMax = 3.3f,
            Gravity = new Vector3(0, -7f, 0),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Emitting = true,
        };
        city.AddChild(spray);
    }

    // ================================================================== one side of the block

    void BuildSide(Node3D s, int side)
    {
        // --- park quadrant (the one counter-clockwise of this side) ---
        // stone path from the plaza out to the sidewalk
        Box(s, new Vector3(0, 0.116f, 8.5f), new Vector3(2.6f, 0.012f, 7f), Palette.PathStone, shadows: false);
        Spawn(new Vector3(6.5f, 0.11f, 6.5f), new Vector2(4.5f, 4.5f), 3f);   // grass
        Spawn(new Vector3(0, 0.12f, 8.5f), new Vector2(1.1f, 3.2f), 1f);      // path

        // trees in the quadrant (skip the recycling-centre corner)
        var station = _sideXf.AffineInverse() * StationPosition;
        for (int i = 0; i < 3; i++)
        {
            for (int tries = 0; tries < 20; tries++)
            {
                var p = new Vector3(_rng.RandfRange(3.5f, 10.5f), 0.11f, _rng.RandfRange(3.5f, 10.5f));
                if (p.Length() < 6.5f) continue;
                if (p.DistanceTo(station) < 4.5f) continue;
                var world = _sideXf * p;
                bool crowded = false;
                foreach (var o in _treeSpots) if (o.DistanceTo(world) < 3.8f) crowded = true;
                if (crowded) continue;
                _treeSpots.Add(world);
                Tree(s, p);
                break;
            }
        }

        // bench + lamp beside the path, flower planter by the plaza
        Bench(s, new Vector3(2.3f, 0.11f, 9f), -90);
        Lamp(s, new Vector3(-1.9f, 0.11f, 10.8f), light: true);
        Planter(s, new Vector3(-2.4f, 0.11f, 5.8f));

        // --- park sidewalk ---
        Box(s, new Vector3(1.5f, 0.06f, 13.5f), new Vector3(27, 0.12f, 3), Palette.Sidewalk, collide: true, shadows: false);
        Box(s, new Vector3(1.5f, 0.065f, 14.92f), new Vector3(27, 0.13f, 0.16f), Palette.Curb, shadows: false);
        Spawn(new Vector3(1.5f, 0.12f, 13.5f), new Vector2(13f, 1.2f), 2f);
        Lamp(s, new Vector3(-8f, 0.12f, 14.4f), light: true);
        Lamp(s, new Vector3(9f, 0.12f, 14.4f), light: true);
        Bin(s, new Vector3(4f, 0.12f, 14.3f));

        // --- road: centre line, gutters, crosswalk ---
        for (float t = -19f; t <= 19f; t += 3.2f)
            if (Mathf.Abs(t) > 4.5f)
                Box(s, new Vector3(t, 0.006f, 19f), new Vector3(1.6f, 0.012f, 0.16f), Palette.LineYellow, shadows: false);
        for (float d = 15.6f; d < 22.6f; d += 0.9f)
            Box(s, new Vector3(0, 0.006f, d), new Vector3(3.2f, 0.012f, 0.45f), Palette.LineWhite, shadows: false);
        Spawn(new Vector3(0, 0, 15.9f), new Vector2(19f, 0.6f), 1.5f); // gutter, park side
        Spawn(new Vector3(0, 0, 22.1f), new Vector2(19f, 0.6f), 1.5f); // gutter, shop side
        Spawn(new Vector3(0, 0, 19f), new Vector2(18f, 2.5f), 0.8f);   // middle of the road

        // --- outer sidewalk (gap where the side street leaves) ---
        Box(s, new Vector3(-13.5f, 0.06f, 24.5f), new Vector3(19, 0.12f, 3), Palette.Sidewalk, collide: true, shadows: false);
        Box(s, new Vector3(15f, 0.06f, 24.5f), new Vector3(22, 0.12f, 3), Palette.Sidewalk, collide: true, shadows: false);
        Box(s, new Vector3(-13.5f, 0.065f, 23.08f), new Vector3(19, 0.13f, 0.16f), Palette.Curb, shadows: false);
        Box(s, new Vector3(15f, 0.065f, 23.08f), new Vector3(22, 0.13f, 0.16f), Palette.Curb, shadows: false);
        Spawn(new Vector3(-13.5f, 0.12f, 24.5f), new Vector2(9f, 1.1f), 2f);
        Spawn(new Vector3(15f, 0.12f, 24.5f), new Vector2(10.5f, 1.1f), 2f);
        foreach (var t in new[] { -18f, -9f, 10f, 19f })
            Lamp(s, new Vector3(t, 0.12f, 23.6f), light: false);
        Bench(s, new Vector3(-13.5f, 0.12f, 25.3f), 180);
        Bench(s, new Vector3(14.5f, 0.12f, 25.3f), 180);
        Bin(s, new Vector3(-5.5f, 0.12f, 23.7f));
        Hydrant(s, new Vector3(6f, 0.12f, 23.6f));
        Planter(s, new Vector3(22f, 0.12f, 25.2f));
        StreetTree(s, new Vector3(-21f, 0.12f, 24.2f));
        StreetTree(s, new Vector3(12f, 0.12f, 24.2f));

        // crosswalk across the side street
        for (float t = -3.6f; t <= 3.6f; t += 0.9f)
            Box(s, new Vector3(t, 0.006f, 24.5f), new Vector3(0.45f, 0.012f, 2.4f), Palette.LineWhite, shadows: false);

        // --- buildings around the ring ---
        Row(s, -26f, -7f, rightEdgeIsStreet: true);
        Row(s, 7f, 38f, leftEdgeIsStreet: true);

        // --- side street ---
        SideStreet(s, side);
    }

    void Row(Node3D s, float tStart, float tEnd, bool leftEdgeIsStreet = false, bool rightEdgeIsStreet = false)
    {
        float t = tStart;
        while (t < tEnd - 0.01f)
        {
            float w = _rng.RandfRange(6f, 11f);
            if (tEnd - (t + w) < 4f) w = tEnd - t;
            bool touchesLeft = leftEdgeIsStreet && Mathf.Abs(t - tStart) < 0.01f;
            bool touchesRight = rightEdgeIsStreet && Mathf.Abs(t + w - tEnd) < 0.01f;
            float depth = touchesLeft || touchesRight ? 12f : _rng.RandfRange(9f, 13f);
            float h = _rng.RandfRange(7f, 17f);
            var faces = new List<Face> { Face.NegZ };
            if (touchesLeft) faces.Add(Face.NegX);
            if (touchesRight) faces.Add(Face.PosX);
            Building(s, t, t + w, 26f, 26f + depth, h, faces);
            t += w;
        }
    }

    void SideStreet(Node3D s, int side)
    {
        // sidewalks
        Box(s, new Vector3(5.5f, 0.06f, 41f), new Vector3(3, 0.12f, 30), Palette.Sidewalk, collide: true, shadows: false);
        Box(s, new Vector3(-5.5f, 0.06f, 41f), new Vector3(3, 0.12f, 30), Palette.Sidewalk, collide: true, shadows: false);
        Box(s, new Vector3(4.08f, 0.065f, 41f), new Vector3(0.16f, 0.13f, 30), Palette.Curb, shadows: false);
        Box(s, new Vector3(-4.08f, 0.065f, 41f), new Vector3(0.16f, 0.13f, 30), Palette.Curb, shadows: false);
        Spawn(new Vector3(5.5f, 0.12f, 41f), new Vector2(1.1f, 14f), 1.2f);
        Spawn(new Vector3(-5.5f, 0.12f, 41f), new Vector2(1.1f, 14f), 1.2f);
        Spawn(new Vector3(0, 0, 38f), new Vector2(3.5f, 11f), 1.2f);

        for (float d = 28f; d < 50f; d += 3.2f)
            Box(s, new Vector3(0, 0.006f, d), new Vector3(0.16f, 0.012f, 1.6f), Palette.LineYellow, shadows: false);

        Lamp(s, new Vector3(6.4f, 0.12f, 32f), light: true);
        Lamp(s, new Vector3(-6.4f, 0.12f, 44f), light: true);
        Bench(s, new Vector3(-6.3f, 0.12f, 36f), 90);
        Planter(s, new Vector3(6.2f, 0.12f, 47f));

        // buildings lining the street
        float d0 = 38f;
        while (d0 < 56f - 0.01f)
        {
            float w = _rng.RandfRange(5f, 9f);
            if (56f - (d0 + w) < 3.5f) w = 56f - d0;
            Building(s, -19f, -7f, d0, d0 + w, _rng.RandfRange(8f, 16f), new List<Face> { Face.PosX });
            Building(s, 7f, 19f, d0, d0 + w, _rng.RandfRange(8f, 16f), new List<Face> { Face.NegX });
            d0 += w;
        }
        Building(s, -19f, 19f, 56f, 64f, _rng.RandfRange(12f, 18f), new List<Face> { Face.NegZ });

        // festival barricade: this is why there is no traffic today
        for (int i = -1; i <= 1; i += 2)
        {
            var b = new Node3D { Position = new Vector3(i * 2f, 0, 50f) };
            s.AddChild(b);
            for (int k = 0; k < 4; k++)
                Box(b, new Vector3(-1.2f + k * 0.8f, 0.85f, 0), new Vector3(0.8f, 0.25f, 0.08f), k % 2 == 0 ? new Color("f7efe2") : new Color("e8743b"));
            Box(b, new Vector3(-1.4f, 0.45f, 0), new Vector3(0.1f, 0.9f, 0.5f), new Color("6f4a3a"));
            Box(b, new Vector3(1.4f, 0.45f, 0), new Vector3(0.1f, 0.9f, 0.5f), new Color("6f4a3a"));
            Static(b, new Vector3(0, 0.5f, 0), new BoxShape3D { Size = new Vector3(3, 1, 0.5f) }, Vector3.Zero);
        }
        var sign = new Label3D
        {
            Text = side % 2 == 0 ? "STREET FAIR\nNO CARS TODAY" : "BLOCK PARTY\nPEDESTRIANS ONLY",
            FontSize = 48,
            OutlineSize = 12,
            PixelSize = 0.006f,
            Modulate = new Color("fff4e0"),
            OutlineModulate = Palette.Ink,
            Position = new Vector3(0, 1.45f, 50f),
            RotationDegrees = new Vector3(0, 180, 0),
        };
        s.AddChild(sign);

        // bunting across the street
        foreach (var d in new[] { 30f, 37f, 44f })
            Bunting(new Vector3(-7f, 5.6f, d), new Vector3(7f, 5.6f, d), 0.8f);
    }

    // ================================================================== buildings

    void Building(Node3D s, float x0, float x1, float z0, float z1, float h, List<Face> windowFaces)
    {
        var size = new Vector3(x1 - x0, h, z1 - z0);
        var center = new Vector3((x0 + x1) * 0.5f, h * 0.5f, (z0 + z1) * 0.5f);
        var body = Pick(Palette.Buildings);
        var trim = Pick(Palette.Trims);
        Box(s, center, size, body, collide: true);
        Box(s, new Vector3(center.X, h + 0.15f, center.Z), new Vector3(size.X + 0.3f, 0.3f, size.Z + 0.3f), trim);
        Box(s, new Vector3(center.X, 0.3f, center.Z), new Vector3(size.X + 0.1f, 0.6f, size.Z + 0.1f), body.Darkened(0.25f));

        // rooftop bits
        if (_rng.Randf() < 0.6f)
            Box(s, new Vector3(center.X + _rng.RandfRange(-1, 1), h + 0.7f, center.Z + _rng.RandfRange(0, 2)), new Vector3(1.4f, 1f, 1.1f), new Color("b9b5ad"));
        if (_rng.Randf() < 0.2f && size.X > 6)
        {
            var wt = new Vector3(center.X - 1.5f, h + 1.6f, center.Z + 2f);
            Cyl(s, wt, 0.9f, 0.9f, 1.8f, new Color("9a6a4a"), segments: 10);
            Cyl(s, wt + new Vector3(0, 1.25f, 0), 0.1f, 1.05f, 0.7f, new Color("6f4a3a"), segments: 10);
        }

        foreach (var f in windowFaces)
        {
            Vector3 n, c;
            float width;
            switch (f)
            {
                case Face.NegZ: n = Vector3.Forward; c = new Vector3(center.X, 0, z0); width = size.X; break;
                case Face.PosZ: n = Vector3.Back; c = new Vector3(center.X, 0, z1); width = size.X; break;
                case Face.NegX: n = Vector3.Left; c = new Vector3(x0, 0, center.Z); width = size.Z; break;
                default: n = Vector3.Right; c = new Vector3(x1, 0, center.Z); width = size.Z; break;
            }
            Facade(s, new Transform3D(new Basis(Vector3.Up.Cross(n), Vector3.Up, n), c), width, h);
        }
    }

    /// <summary>Windows, storefront, awning and sign. Facade frame: X along the wall, +Z out of it.</summary>
    void Facade(Node3D s, Transform3D frame, float width, float h)
    {
        var fac = new Node3D { Transform = frame };
        s.AddChild(fac);
        var toWorld = _sideXf * frame;

        // upper floor windows (multimeshed)
        int cols = Mathf.Max(1, Mathf.FloorToInt((width - 1.6f) / 2.3f));
        float span = (cols - 1) * 2.3f;
        for (float y = 5.0f; y < h - 1.3f; y += 3.2f)
        {
            for (int i = 0; i < cols; i++)
            {
                float x = -span * 0.5f + i * 2.3f;
                _frames.Add(toWorld * new Transform3D(Basis.Identity, new Vector3(x, y, 0.03f)));
                var pane = toWorld * new Transform3D(Basis.Identity, new Vector3(x, y, 0.06f));
                (_rng.Randf() < 0.3f ? _panesLit : _panesDark).Add(pane);
            }
        }

        // ground floor storefront
        if (width < 4.5f) return;
        float shopW = Mathf.Min(width - 2.2f, 7f);
        bool lit = _rng.Randf() < 0.5f;
        Box(fac, new Vector3(-0.6f, 1.7f, 0.05f), new Vector3(shopW - 1.6f, 1.9f, 0.1f),
            lit ? new Color("ffd9a0") : new Color("4b5a73"), emission: lit ? 0.6f : 0f);
        Box(fac, new Vector3(shopW * 0.5f - 0.3f, 1.2f, 0.05f), new Vector3(1.0f, 2.2f, 0.1f), new Color("6f4a3a"));
        Box(fac, new Vector3(0, 0.62f, 0.12f), new Vector3(shopW, 0.12f, 0.24f), new Color("f2dcc0"));

        var awning = Pick(Palette.Awnings);
        Box(fac, new Vector3(0, 3.25f, 0.65f), new Vector3(shopW + 0.4f, 0.08f, 1.4f), awning, rotDeg: new Vector3(16, 0, 0));
        Box(fac, new Vector3(0, 3.06f, 1.33f), new Vector3(shopW + 0.4f, 0.22f, 0.05f), awning.Lightened(0.25f));

        var sign = new Label3D
        {
            Text = ShopNames[_rng.RandiRange(0, ShopNames.Length - 1)],
            FontSize = 64,
            OutlineSize = 14,
            PixelSize = 0.008f,
            Modulate = new Color("fff4e0"),
            OutlineModulate = Palette.Ink,
            Position = new Vector3(0, 3.95f, 0.06f),
            Shaded = false,
        };
        fac.AddChild(sign);
    }

    void BuildMultiMeshes(Node3D city)
    {
        MultiMeshOf(city, "WindowFrames", new BoxMesh { Size = new Vector3(1.35f, 1.75f, 0.06f) }, Toon.Mat(new Color("f2e4cc")), _frames);
        MultiMeshOf(city, "WindowsDark", new BoxMesh { Size = new Vector3(1.05f, 1.45f, 0.06f) }, Toon.Mat(new Color("566a86"), shine: 0.4f), _panesDark);
        MultiMeshOf(city, "WindowsLit", new BoxMesh { Size = new Vector3(1.05f, 1.45f, 0.06f) },
            Toon.Mat(new Color("ffcf8a"), emission: 1.1f, emissionColor: new Color("ffc070")), _panesLit);
        MultiMeshOf(city, "BuntingRope", new BoxMesh { Size = new Vector3(1, 0.025f, 0.025f) }, Toon.Mat(new Color("5a4038")), _ropes);

        var mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            Mesh = new PrismMesh { Size = new Vector3(0.36f, 0.45f, 0.02f) },
            InstanceCount = _flags.Count,
        };
        for (int i = 0; i < _flags.Count; i++)
        {
            mm.SetInstanceTransform(i, _flags[i].xf);
            mm.SetInstanceColor(i, _flags[i].c);
        }
        city.AddChild(new MultiMeshInstance3D { Name = "BuntingFlags", Multimesh = mm, MaterialOverride = Toon.VertexColored() });
    }

    static void MultiMeshOf(Node3D parent, string name, Mesh mesh, Material mat, List<Transform3D> xfs)
    {
        var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = mesh, InstanceCount = xfs.Count };
        for (int i = 0; i < xfs.Count; i++) mm.SetInstanceTransform(i, xfs[i]);
        parent.AddChild(new MultiMeshInstance3D
        {
            Name = name,
            Multimesh = mm,
            MaterialOverride = mat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
    }

    // ================================================================== props

    void Tree(Node3D parent, Vector3 pos)
    {
        var t = new Node3D { Position = pos, RotationDegrees = new Vector3(0, _rng.RandfRange(0, 360), 0) };
        parent.AddChild(t);
        Cyl(t, new Vector3(0, 1.3f, 0), 0.14f, 0.22f, 2.6f, Palette.Bark, segments: 7);
        Static(t, new Vector3(0, 1.5f, 0), new CylinderShape3D { Radius = 0.25f, Height = 3f }, Vector3.Zero);
        var leaf = Pick(Palette.Foliage);
        int blobs = _rng.RandiRange(2, 3);
        for (int i = 0; i < blobs; i++)
        {
            float r = _rng.RandfRange(1.0f, 1.45f);
            var src = new SphereMesh { Radius = r, Height = r * 1.8f, RadialSegments = 9, Rings = 6 };
            var mesh = ProcMesh.Crumple(src, (int)_rng.Randi(), 0.12f, 0.01f, Vector3.One);
            var off = new Vector3(_rng.RandfRange(-0.7f, 0.7f), 3.1f + i * 0.55f, _rng.RandfRange(-0.7f, 0.7f));
            ProcMesh.Instance(mesh, Toon.Mat(leaf.Lightened(i * 0.06f), rim: 0.3f), t, off);
        }
    }

    void StreetTree(Node3D parent, Vector3 pos)
    {
        Box(parent, pos + new Vector3(0, 0.01f, 0), new Vector3(1.3f, 0.02f, 1.3f), new Color("6b4f3f"), shadows: false);
        Tree(parent, pos);
    }

    void Lamp(Node3D parent, Vector3 pos, bool light)
    {
        var l = new Node3D { Position = pos };
        parent.AddChild(l);
        Cyl(l, new Vector3(0, 1.9f, 0), 0.05f, 0.08f, 3.8f, Palette.MetalGreen, segments: 8);
        Static(l, new Vector3(0, 1.9f, 0), new CylinderShape3D { Radius = 0.12f, Height = 3.8f }, Vector3.Zero);
        Cyl(l, new Vector3(0, 0.2f, 0), 0.13f, 0.16f, 0.4f, Palette.MetalGreen, segments: 8);
        Cyl(l, new Vector3(0, 3.95f, 0), 0.05f, 0.24f, 0.22f, Palette.MetalGreen, segments: 8);
        var glow = ProcMesh.Instance(new SphereMesh { Radius = 0.17f, Height = 0.34f, RadialSegments = 8, Rings = 4 },
            Toon.Mat(Palette.LampGlow, emission: 2.2f), l, new Vector3(0, 3.78f, 0), shadows: false);
        if (light)
            glow.AddChild(new OmniLight3D
            {
                LightColor = new Color("ffc98a"),
                LightEnergy = 1.4f,
                OmniRange = 7.5f,
                ShadowEnabled = false,
                Position = new Vector3(0, -0.2f, 0),
            });
    }

    void Bench(Node3D parent, Vector3 pos, float rotY)
    {
        var b = new Node3D { Position = pos, RotationDegrees = new Vector3(0, rotY, 0) };
        parent.AddChild(b);
        for (int i = 0; i < 3; i++)
            Box(b, new Vector3(0, 0.45f, 0.14f - i * 0.15f), new Vector3(1.7f, 0.05f, 0.12f), Palette.Wood);
        Box(b, new Vector3(0, 0.75f, -0.24f), new Vector3(1.7f, 0.12f, 0.05f), Palette.Wood, rotDeg: new Vector3(-12, 0, 0));
        Box(b, new Vector3(0, 0.92f, -0.27f), new Vector3(1.7f, 0.12f, 0.05f), Palette.Wood, rotDeg: new Vector3(-12, 0, 0));
        foreach (var x in new[] { -0.7f, 0.7f })
        {
            Box(b, new Vector3(x, 0.22f, 0), new Vector3(0.06f, 0.44f, 0.45f), Palette.MetalGreen);
            Box(b, new Vector3(x, 0.7f, -0.26f), new Vector3(0.06f, 0.6f, 0.05f), Palette.MetalGreen, rotDeg: new Vector3(-12, 0, 0));
        }
        Static(b, new Vector3(0, 0.45f, -0.05f), new BoxShape3D { Size = new Vector3(1.75f, 0.9f, 0.5f) }, Vector3.Zero);
    }

    void Bin(Node3D parent, Vector3 pos)
    {
        Cyl(parent, pos + new Vector3(0, 0.45f, 0), 0.3f, 0.26f, 0.9f, Palette.MetalGreen, collide: true, segments: 10);
        Cyl(parent, pos + new Vector3(0, 0.92f, 0), 0.33f, 0.33f, 0.06f, new Color("2f5146"), segments: 10);
    }

    void Hydrant(Node3D parent, Vector3 pos)
    {
        var red = new Color("d9483b");
        Cyl(parent, pos + new Vector3(0, 0.3f, 0), 0.12f, 0.14f, 0.6f, red, collide: true, segments: 8);
        Cyl(parent, pos + new Vector3(0, 0.66f, 0), 0.04f, 0.13f, 0.14f, red.Darkened(0.15f), segments: 8);
        Box(parent, pos + new Vector3(0, 0.4f, 0), new Vector3(0.36f, 0.08f, 0.08f), red.Darkened(0.1f));
    }

    void Planter(Node3D parent, Vector3 pos)
    {
        Box(parent, pos + new Vector3(0, 0.3f, 0), new Vector3(1.2f, 0.6f, 0.7f), new Color("b8794f"), collide: true);
        Box(parent, pos + new Vector3(0, 0.6f, 0), new Vector3(1.1f, 0.04f, 0.6f), new Color("5b3f30"), shadows: false);
        for (int i = 0; i < 7; i++)
        {
            var p = pos + new Vector3(_rng.RandfRange(-0.45f, 0.45f), _rng.RandfRange(0.7f, 0.85f), _rng.RandfRange(-0.22f, 0.22f));
            ProcMesh.Instance(new SphereMesh { Radius = 0.09f, Height = 0.16f, RadialSegments = 6, Rings = 3 },
                Toon.Mat(Pick(Palette.Flowers)), parent, p);
        }
        ProcMesh.Instance(ProcMesh.Crumple(new SphereMesh { Radius = 0.5f, Height = 0.4f, RadialSegments = 8, Rings = 4 }, 3, 0.05f, 0.02f, new Vector3(1.1f, 0.6f, 0.6f)),
            Toon.Mat(Palette.GrassDark), parent, pos + new Vector3(0, 0.66f, 0));
    }

    void Bunting(Vector3 a, Vector3 b, float sag)
    {
        Vector3 At(float u) => a.Lerp(b, u) + Vector3.Down * sag * (1f - (2f * u - 1f) * (2f * u - 1f));

        const int segs = 10;
        for (int i = 0; i < segs; i++)
        {
            var p0 = At(i / (float)segs);
            var p1 = At((i + 1) / (float)segs);
            var dir = p1 - p0;
            var x = dir.Normalized();
            var z = x.Cross(Vector3.Up).Normalized();
            var y = z.Cross(x);
            // unit box stretched along the segment
            _ropes.Add(_sideXf * new Transform3D(new Basis(x * dir.Length(), y, z), (p0 + p1) * 0.5f));
        }

        const int flags = 22;
        for (int i = 1; i < flags; i++)
        {
            var p = At(i / (float)flags) + Vector3.Down * 0.24f;
            var basis = new Basis(Vector3.Back, Mathf.Pi).Rotated(Vector3.Up, _rng.RandfRange(-0.15f, 0.15f));
            _flags.Add((_sideXf * new Transform3D(basis, p), Palette.Bunting[i % Palette.Bunting.Length]));
        }
    }

    void Bounds(Node3D city)
    {
        // Safety walls well behind the buildings.
        const float r = 70f;
        Static(city, new Vector3(0, 10, r), new BoxShape3D { Size = new Vector3(2 * r, 20, 1) }, Vector3.Zero);
        Static(city, new Vector3(0, 10, -r), new BoxShape3D { Size = new Vector3(2 * r, 20, 1) }, Vector3.Zero);
        Static(city, new Vector3(r, 10, 0), new BoxShape3D { Size = new Vector3(1, 20, 2 * r) }, Vector3.Zero);
        Static(city, new Vector3(-r, 10, 0), new BoxShape3D { Size = new Vector3(1, 20, 2 * r) }, Vector3.Zero);
    }
}
