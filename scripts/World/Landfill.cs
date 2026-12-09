using System;
using System.Collections.Generic;
using Godot;

namespace CozyTrash;

/// <summary>
/// Builds the level: one enormous landfill mountain on a dusty plain.
///
/// The mountain is a procedural height field: an irregular, slightly oval mound with a
/// flat-ish summit, terraced benches (like a real compacted landfill), noise, and a dirt
/// road that spirals up to the top the way the dump trucks go. The surface is drawn by
/// landfill.gdshader as a packed garbage patchwork; the grabbable trash is scattered on
/// top of it by <see cref="TrashField"/> using <see cref="SurfacePoint"/> and
/// <see cref="DumpSite"/>.
///
/// Around it: parked garbage trucks, half-buried bags and tyres, tarps, smoke, circling
/// kites, a perimeter fence and a hazy city skyline far away.
/// </summary>
public sealed class Landfill
{
    public const float Radius = 100f;   // footprint radius before the oval stretch
    public const float Peak = 48f;
    const float StretchX = 1.12f, StretchZ = 0.92f;
    const int N = 273;                   // height samples per side, 1 m apart
    const float Origin = -136f;
    const float Bound = 145f;            // fence

    // spiral road
    const int RoadSamples = 1000;
    const float RoadTurns = 2.2f;
    const float RoadHalfWidth = 3.2f;
    const float RoadBlend = 7f;

    public Vector3 PlayerSpawn { get; private set; }
    public Transform3D BaseStation { get; private set; }
    public Transform3D SummitStation { get; private set; }

    readonly Node3D _root;
    readonly RandomNumberGenerator _rng = new();
    readonly FastNoiseLite _noise, _rim, _speck;
    readonly float[] _h = new float[N * N];
    readonly Color[] _col = new Color[N * N];
    readonly bool[] _fixed = new bool[N * N];
    readonly Vector3[] _road = new Vector3[RoadSamples];
    Node3D _world;

    public Landfill(Node3D root, ulong seed)
    {
        _root = root;
        _rng.Seed = seed;
        int s = (int)(seed % 100000);
        _noise = new FastNoiseLite { Seed = s, NoiseType = FastNoiseLite.NoiseTypeEnum.Simplex, Frequency = 0.025f, FractalType = FastNoiseLite.FractalTypeEnum.Fbm, FractalOctaves = 4 };
        _rim = new FastNoiseLite { Seed = s + 1, NoiseType = FastNoiseLite.NoiseTypeEnum.Simplex, Frequency = 0.03f };
        _speck = new FastNoiseLite { Seed = s + 2, NoiseType = FastNoiseLite.NoiseTypeEnum.Simplex, Frequency = 0.09f };
    }

    public void Build()
    {
        _world = new Node3D { Name = "Landfill" };
        _root.AddChild(_world);

        ShapeMountain();
        CarveRoad();
        PlaceStations();
        Relax(1.2f);
        Paint();
        BuildTerrain();
        BuildPlain();
        BuildFence();
        BuildTrucks();
        BuildDeco();
        BuildSkyline();
        BuildSmoke();
        _world.AddChild(new BirdFlock { Name = "Kites", Seed = _rng.Randi() });
    }

    // ================================================================== shape

    static int Idx(int x, int z) => z * N + x;

    float RimRadius(float ang) => Radius * (1f + 0.1f * _rim.GetNoise2D(Mathf.Cos(ang) * 40f, Mathf.Sin(ang) * 40f));

    float Raw(float x, float z)
    {
        float dx = x / StretchX, dz = z / StretchZ;
        float r = Mathf.Sqrt(dx * dx + dz * dz);
        float u = r / RimRadius(Mathf.Atan2(dz, dx));
        if (u >= 1f) return 0f;
        float prof = u < 0.28f ? 1f : 1f - Mathf.SmoothStep(0f, 1f, (u - 0.28f) / 0.72f);
        float h = Peak * prof;
        // compacted landfills are built in benches
        float t = h / 7f;
        float fl = Mathf.Floor(t);
        float terr = (fl + Mathf.SmoothStep(0.62f, 1f, t - fl)) * 7f;
        h = Mathf.Lerp(h, terr, 0.55f);
        h += _noise.GetNoise2D(x, z) * 3.2f * Mathf.Clamp(h / 4f, 0f, 1f);
        return Mathf.Max(h, 0f);
    }

    void ShapeMountain()
    {
        for (int z = 0; z < N; z++)
            for (int x = 0; x < N; x++)
                _h[Idx(x, z)] = Raw(Origin + x, Origin + z);
    }

    void CarveRoad()
    {
        // sample the spiral (in un-stretched space), from the foot to the summit
        float theta0 = Mathf.Pi / 2f;
        var hs = new float[RoadSamples];
        for (int k = 0; k < RoadSamples; k++)
        {
            float s = k / (float)(RoadSamples - 1);
            float th = theta0 + s * RoadTurns * Mathf.Tau;
            float rd = Mathf.Lerp(1.14f, 0.3f, s) * Radius;
            float x = Mathf.Cos(th) * rd * StretchX, z = Mathf.Sin(th) * rd * StretchZ;
            _road[k] = new Vector3(x, 0, z);
            hs[k] = Raw(x, z);
        }
        // smooth it, then never go downhill, and keep the grade drivable
        var tmp = new float[RoadSamples];
        for (int pass = 0; pass < 4; pass++)
        {
            for (int k = 0; k < RoadSamples; k++)
            {
                float sum = 0;
                int c = 0;
                for (int j = Math.Max(0, k - 14); j <= Math.Min(RoadSamples - 1, k + 14); j++) { sum += hs[j]; c++; }
                tmp[k] = sum / c;
            }
            Array.Copy(tmp, hs, RoadSamples);
        }
        hs[0] = 0f;
        for (int k = 1; k < RoadSamples; k++)
        {
            float step = _road[k].DistanceTo(_road[k - 1]);
            hs[k] = Mathf.Clamp(hs[k], hs[k - 1], hs[k - 1] + step * 0.14f);
        }
        for (int k = 0; k < RoadSamples; k++) _road[k].Y = hs[k];

        // bin samples so each height sample only checks nearby road samples
        const float Bin = 8f;
        var bins = new Dictionary<Vector2I, List<int>>();
        for (int k = 0; k < RoadSamples; k++)
        {
            var b = new Vector2I(Mathf.FloorToInt(_road[k].X / Bin), Mathf.FloorToInt(_road[k].Z / Bin));
            if (!bins.TryGetValue(b, out var l)) bins[b] = l = new List<int>();
            l.Add(k);
        }
        for (int z = 0; z < N; z++)
            for (int x = 0; x < N; x++)
            {
                float wx = Origin + x, wz = Origin + z;
                int bx = Mathf.FloorToInt(wx / Bin), bz = Mathf.FloorToInt(wz / Bin);
                float best = float.MaxValue;
                int bi = -1;
                for (int i = -1; i <= 1; i++)
                    for (int j = -1; j <= 1; j++)
                    {
                        if (!bins.TryGetValue(new Vector2I(bx + i, bz + j), out var l)) continue;
                        foreach (int k in l)
                        {
                            float ddx = _road[k].X - wx, ddz = _road[k].Z - wz;
                            float d2 = ddx * ddx + ddz * ddz;
                            if (d2 < best) { best = d2; bi = k; }
                        }
                    }
                if (bi < 0) continue;
                float d = Mathf.Sqrt(best);
                if (d >= RoadBlend) continue;
                int id = Idx(x, z);
                float w = 1f - Mathf.SmoothStep(RoadHalfWidth, RoadBlend, d);
                _h[id] = Mathf.Lerp(_h[id], _road[bi].Y, w);
                float road = 1f - Mathf.SmoothStep(RoadHalfWidth - 0.6f, RoadHalfWidth + 0.3f, d);
                _col[id].G = Mathf.Max(_col[id].G, road);
                if (d < RoadHalfWidth) _fixed[id] = true;
            }
    }

    void PlaceStations()
    {
        // the foot of the road: player spawn and the first recycling stand
        var start = _road[0];
        PlayerSpawn = new Vector3(start.X + 6f, 0.3f, start.Z + 16f);
        var bs = new Vector3(start.X - 10f, 0f, start.Z + 10f);
        BaseStation = new Transform3D(Facing(bs, PlayerSpawn + new Vector3(4f, 0, -6f)), bs);
        Flatten(bs, 0f, 10f, 16f);
        Flatten(PlayerSpawn, 0f, 6f, 12f);

        // the summit stand, just past the end of the road
        var end = _road[^1];
        var prev = _road[^20];
        var fwd = new Vector3(end.X - prev.X, 0, end.Z - prev.Z).Normalized();
        var ss = end + fwd * 9f;
        Flatten(ss, end.Y, 11f, 19f);
        Flatten(end, end.Y, 6f, 10f);
        ss.Y = end.Y;
        SummitStation = new Transform3D(Facing(ss, end), ss);
    }

    /// <summary>Basis whose +Z (the station's front) points from <paramref name="from"/> to <paramref name="to"/>.</summary>
    static Basis Facing(Vector3 from, Vector3 to)
    {
        var d = to - from;
        return new Basis(Vector3.Up, Mathf.Atan2(d.X, d.Z));
    }

    void Flatten(Vector3 c, float height, float inner, float outer)
    {
        for (int z = 0; z < N; z++)
            for (int x = 0; x < N; x++)
            {
                float dx = Origin + x - c.X, dz = Origin + z - c.Z;
                float d = Mathf.Sqrt(dx * dx + dz * dz);
                if (d >= outer) continue;
                int id = Idx(x, z);
                _h[id] = Mathf.Lerp(_h[id], height, 1f - Mathf.SmoothStep(inner, outer, d));
                if (d < inner) { _fixed[id] = true; _col[id].B = 1f; }
            }
    }

    /// <summary>
    /// Limit how steep the slopes get (two-pass chamfer: only ever lowers ground), so
    /// the terraces read as benches instead of walls. Road and pads are left alone.
    /// </summary>
    void Relax(float maxStep)
    {
        for (int z = 0; z < N; z++)
            for (int x = 0; x < N; x++)
            {
                int i = Idx(x, z);
                if (_fixed[i]) continue;
                float h = _h[i];
                if (x > 0) h = Mathf.Min(h, _h[i - 1] + maxStep);
                if (z > 0) h = Mathf.Min(h, _h[i - N] + maxStep);
                _h[i] = h;
            }
        for (int z = N - 1; z >= 0; z--)
            for (int x = N - 1; x >= 0; x--)
            {
                int i = Idx(x, z);
                if (_fixed[i]) continue;
                float h = _h[i];
                if (x < N - 1) h = Mathf.Min(h, _h[i + 1] + maxStep);
                if (z < N - 1) h = Mathf.Min(h, _h[i + N] + maxStep);
                _h[i] = h;
            }
    }

    void Paint()
    {
        for (int z = 0; z < N; z++)
            for (int x = 0; x < N; x++)
            {
                int i = Idx(x, z);
                float wx = Origin + x, wz = Origin + z;
                float speck = _speck.GetNoise2D(wx, wz);
                // garbage covers the mound and spills onto the plain in blotches
                float trash = Mathf.Clamp(_h[i] / 1.5f + speck * 0.6f - 0.1f, 0f, 1f);
                float pad = _col[i].B;
                trash *= 1f - Mathf.Max(_col[i].G, pad) * 0.85f;
                _col[i] = new Color(trash, _col[i].G * (1f - pad) + pad * 0.6f, 0f);
            }
    }

    // ================================================================== queries

    /// <summary>Ground height of the mountain (0 on the plain), matching the rendered triangles.</summary>
    public float HeightAt(float x, float z)
    {
        float fx = x - Origin, fz = z - Origin;
        if (fx < 0 || fz < 0 || fx >= N - 1 || fz >= N - 1) return 0f;
        int ix = (int)fx, iz = (int)fz;
        fx -= ix;
        fz -= iz;
        float a = _h[Idx(ix, iz)], b = _h[Idx(ix + 1, iz)], c = _h[Idx(ix, iz + 1)], d = _h[Idx(ix + 1, iz + 1)];
        return fx + fz <= 1f
            ? a + (b - a) * fx + (c - a) * fz
            : d + (c - d) * (1f - fx) + (b - d) * (1f - fz);
    }

    public Vector3 NormalAt(float x, float z)
    {
        const float e = 0.5f;
        return new Vector3(HeightAt(x - e, z) - HeightAt(x + e, z), 2f * e, HeightAt(x, z - e) - HeightAt(x, z + e)).Normalized();
    }

    /// <summary>A random point on the mountain (or the dirt around its foot) for loose litter.</summary>
    public Vector3 SurfacePoint(RandomNumberGenerator rng)
    {
        float u = rng.Randf() < 0.85f ? Mathf.Sqrt(rng.Randf()) * 1.02f : rng.RandfRange(1.02f, 1.3f);
        float a = rng.RandfRange(0, Mathf.Tau);
        float x = Mathf.Cos(a) * u * Radius * StretchX, z = Mathf.Sin(a) * u * Radius * StretchZ;
        return new Vector3(x, HeightAt(x, z), z);
    }

    /// <summary>
    /// Where a garbage truck tipped its load: mostly on the downhill edge of the road,
    /// sometimes anywhere on the slopes.
    /// </summary>
    public Vector3 DumpSite(RandomNumberGenerator rng)
    {
        if (rng.Randf() < 0.3f) return SurfacePoint(rng);
        int k = rng.RandiRange(RoadSamples / 25, RoadSamples - 30);
        var p = _road[k];
        var t = _road[k + 1] - _road[k - 1];
        var side = new Vector3(-t.Z, 0, t.X).Normalized();
        var a = p + side * 5f;
        var b = p - side * 5f;
        var outer = HeightAt(a.X, a.Z) < HeightAt(b.X, b.Z) ? side : -side;
        var q = p + outer * rng.RandfRange(3.5f, 7f) + new Vector3(t.X, 0, t.Z).Normalized() * rng.RandfRange(-4f, 4f);
        q.Y = HeightAt(q.X, q.Z);
        return q;
    }

    // ================================================================== meshes

    void BuildTerrain()
    {
        var verts = new Vector3[N * N];
        var norms = new Vector3[N * N];
        for (int z = 0; z < N; z++)
            for (int x = 0; x < N; x++)
            {
                int i = Idx(x, z);
                verts[i] = new Vector3(Origin + x, _h[i], Origin + z);
                float hl = _h[Idx(Math.Max(x - 1, 0), z)], hr = _h[Idx(Math.Min(x + 1, N - 1), z)];
                float hd = _h[Idx(x, Math.Max(z - 1, 0))], hu = _h[Idx(x, Math.Min(z + 1, N - 1))];
                norms[i] = new Vector3(hl - hr, 2f, hd - hu).Normalized();
            }
        var idx = new int[(N - 1) * (N - 1) * 6];
        int n = 0;
        for (int z = 0; z < N - 1; z++)
            for (int x = 0; x < N - 1; x++)
            {
                int a = Idx(x, z), b = a + 1, c = a + N, d = c + 1;
                idx[n++] = a; idx[n++] = b; idx[n++] = c;
                idx[n++] = b; idx[n++] = d; idx[n++] = c;
            }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts;
        arrays[(int)Mesh.ArrayType.Normal] = norms;
        arrays[(int)Mesh.ArrayType.Color] = _col;
        arrays[(int)Mesh.ArrayType.Index] = idx;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        mesh.SurfaceSetMaterial(0, new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/landfill.gdshader") });

        _world.AddChild(new MeshInstance3D { Name = "Mountain", Mesh = mesh });

        // collide against exactly the rendered triangles so trash sits right on the surface
        var body = new StaticBody3D { Name = "MountainBody", CollisionLayer = Layers.World, CollisionMask = 0 };
        body.AddToGroup("ground");
        body.AddChild(new CollisionShape3D { Shape = mesh.CreateTrimeshShape() });
        _world.AddChild(body);
    }

    void BuildPlain()
    {
        var mat = Toon.Mat(new Color("94785e"));
        _world.AddChild(new MeshInstance3D
        {
            Name = "Plain",
            Mesh = new PlaneMesh { Size = new Vector2(1400, 1400) },
            MaterialOverride = mat,
            Position = new Vector3(0, -0.03f, 0),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
        var body = new StaticBody3D { Name = "PlainBody", CollisionLayer = Layers.World, CollisionMask = 0, Position = new Vector3(0, -0.53f, 0) };
        body.AddToGroup("ground");
        body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(600, 1, 600) } });
        _world.AddChild(body);
    }

    void BuildFence()
    {
        var walls = new StaticBody3D { Name = "Boundary", CollisionLayer = Layers.World, CollisionMask = 0 };
        for (int s = 0; s < 4; s++)
        {
            bool alongX = s < 2;
            float sign = s % 2 == 0 ? 1 : -1;
            walls.AddChild(new CollisionShape3D
            {
                Shape = new BoxShape3D { Size = alongX ? new Vector3(Bound * 2 + 2, 20, 1) : new Vector3(1, 20, Bound * 2 + 2) },
                Position = alongX ? new Vector3(0, 10, sign * (Bound + 0.5f)) : new Vector3(sign * (Bound + 0.5f), 10, 0),
            });
        }
        _world.AddChild(walls);

        // posts + sagging wire panels
        var posts = new List<Transform3D>();
        var panels = new List<Transform3D>();
        const float Gap = 4f;
        for (int s = 0; s < 4; s++)
            for (float t = -Bound; t < Bound; t += Gap)
            {
                Vector3 a, b;
                if (s == 0) { a = new Vector3(t, 0, -Bound); b = new Vector3(t + Gap, 0, -Bound); }
                else if (s == 1) { a = new Vector3(t, 0, Bound); b = new Vector3(t + Gap, 0, Bound); }
                else if (s == 2) { a = new Vector3(-Bound, 0, t); b = new Vector3(-Bound, 0, t + Gap); }
                else { a = new Vector3(Bound, 0, t); b = new Vector3(Bound, 0, t + Gap); }
                posts.Add(new Transform3D(new Basis(Vector3.Forward, _rng.RandfRange(-0.05f, 0.05f)), a + Vector3.Up * 1.1f));
                var mid = (a + b) / 2 + Vector3.Up * 1.05f;
                var basis = new Basis(Vector3.Up, s < 2 ? 0 : Mathf.Pi / 2) * new Basis(Vector3.Forward, _rng.RandfRange(-0.02f, 0.02f));
                panels.Add(new Transform3D(basis, mid));
            }
        AddMultiMesh("FencePosts", new CylinderMesh { TopRadius = 0.05f, BottomRadius = 0.05f, Height = 2.2f, RadialSegments = 6, Rings = 1 },
            Toon.Mat(new Color("7d7a74"), shine: 0.3f), posts, null, true);
        var wire = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.45f, 0.44f, 0.42f, 0.55f),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        AddMultiMesh("FenceWire", new QuadMesh { Size = new Vector2(Gap, 1.9f) }, wire, panels, null, false);
    }

    void BuildTrucks()
    {
        var start = _road[0];
        var bs = BaseStation.Origin;
        Truck(new Vector3(start.X + 18f, 0, start.Z + 6f), 1.9f, new Color("e8b33a"));
        Truck(new Vector3(start.X + 26f, 0, start.Z + 2f), 2.3f, new Color("4f9d6a"));
        Truck(new Vector3(bs.X - 9f, 0, bs.Z + 4f), -0.4f, new Color("4f7fc4"));
        // one tipping its load near the top
        var k = RoadSamples * 3 / 4;
        var p = _road[k];
        var t = _road[k + 1] - _road[k - 1];
        var side = new Vector3(-t.Z, 0, t.X).Normalized();
        var a = p + side * 5f;
        var b = p - side * 5f;
        if (HeightAt(a.X, a.Z) > HeightAt(b.X, b.Z)) side = -side; // park on the downhill edge
        Truck(p + side * 1.9f, Mathf.Atan2(t.X, t.Z), new Color("d9483b"), tipped: true);
    }

    void Truck(Vector3 pos, float yaw, Color paint, bool tipped = false)
    {
        pos.Y = HeightAt(pos.X, pos.Z);
        var truck = new StaticBody3D { Name = "GarbageTruck", CollisionLayer = Layers.World, CollisionMask = 0, Position = pos, Rotation = new Vector3(0, yaw, 0) };
        _world.AddChild(truck);
        var dark = Toon.Mat(new Color("3b3536"));
        var body = Toon.Mat(paint);
        var trim = Toon.Mat(new Color("efe6d6"));
        // cab at +Z, container behind
        ProcMesh.Instance(new BoxMesh { Size = new Vector3(2.4f, 2.1f, 1.9f) }, body, truck, new Vector3(0, 1.55f, 2.6f));
        ProcMesh.Instance(new BoxMesh { Size = new Vector3(2.2f, 0.8f, 0.06f) }, Toon.Mat(new Color("7fa7c9"), shine: 0.6f), truck, new Vector3(0, 2.05f, 3.56f), false);
        var box = new Node3D { Position = new Vector3(0, 0.75f, 1.6f) };
        truck.AddChild(box);
        if (tipped) box.Rotation = new Vector3(0.55f, 0, 0);
        ProcMesh.Instance(new BoxMesh { Size = new Vector3(2.5f, 2.6f, 5f) }, body, box, new Vector3(0, 1.3f, -2.6f));
        ProcMesh.Instance(new BoxMesh { Size = new Vector3(2.56f, 0.3f, 5.05f) }, trim, box, new Vector3(0, 1.9f, -2.6f), false);
        ProcMesh.Instance(new BoxMesh { Size = new Vector3(2.3f, 0.35f, 7.6f) }, dark, truck, new Vector3(0, 0.62f, -0.6f));
        foreach (var z in new[] { 2.5f, -1.6f, -3.3f })
            foreach (var x in new[] { -1.15f, 1.15f })
                ProcMesh.Instance(new CylinderMesh { TopRadius = 0.5f, BottomRadius = 0.5f, Height = 0.4f, RadialSegments = 10, Rings = 1 },
                    dark, truck, new Vector3(x, 0.5f, z), true).Rotation = new Vector3(0, 0, Mathf.Pi / 2);
        truck.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(2.6f, 3.2f, 7.8f) }, Position = new Vector3(0, 1.6f, -0.4f) });
    }

    void BuildDeco()
    {
        // half-buried junk too big for the bag: sacks, tyres, tarps, mattresses
        var sacks = new List<Transform3D>();
        var sackCol = new List<Color>();
        var tyres = new List<Transform3D>();
        var tarps = new List<Transform3D>();
        var tarpCol = new List<Color>();
        Color[] sackColors = { new("2b282e"), new("2b282e"), new("3a3640"), new("e9e4d8"), new("5f88b8"), new("7f9a6a"), new("c9b48a") };
        Color[] tarpColors = { new("4a78b5"), new("3f6fa8"), new("d27d3d"), new("6e8f5a"), new("b8b2a6"), new("c85a5a") };

        for (int i = 0; i < 2600; i++)
        {
            var p = SurfacePoint(_rng);
            if (p.Y < 0.4f || OnRoadOrPad(p)) continue;
            var n = NormalAt(p.X, p.Z);
            var align = AlignTo(n) * new Basis(Vector3.Up, _rng.RandfRange(0, Mathf.Tau));
            float r = _rng.Randf();
            if (r < 0.68f)
            {
                float s = _rng.RandfRange(0.7f, 1.5f);
                sacks.Add(new Transform3D(align * Basis.FromScale(new Vector3(s, s * _rng.RandfRange(0.6f, 0.9f), s * _rng.RandfRange(0.8f, 1.2f))), p - n * 0.15f * s));
                sackCol.Add(sackColors[_rng.RandiRange(0, sackColors.Length - 1)]);
            }
            else if (r < 0.85f)
            {
                var tilt = new Basis(Vector3.Right, _rng.RandfRange(-0.5f, 0.5f));
                tyres.Add(new Transform3D(align * tilt, p + n * 0.05f));
            }
            else
            {
                var tilt = new Basis(Vector3.Right, _rng.RandfRange(-0.15f, 0.15f));
                tarps.Add(new Transform3D(align * tilt, p + n * 0.04f));
                tarpCol.Add(tarpColors[_rng.RandiRange(0, tarpColors.Length - 1)]);
            }
        }
        var sackMesh = ProcMesh.Crumple(new SphereMesh { Radius = 0.55f, Height = 0.9f, RadialSegments = 9, Rings = 5 }, 3, 0.07f, 0.06f, Vector3.One);
        AddMultiMesh("Sacks", sackMesh, Toon.VertexColored(0.35f), sacks, sackCol, false);
        AddMultiMesh("Tyres", ProcMesh.Faceted(new TorusMesh { InnerRadius = 0.24f, OuterRadius = 0.46f, Rings = 12, RingSegments = 6 }),
            Toon.Mat(new Color("2f2b2d")), tyres, null, false);
        var tarpMesh = ProcMesh.Crumple(new BoxMesh { Size = new Vector3(2.6f, 0.04f, 1.9f), SubdivideWidth = 4, SubdivideDepth = 3 }, 9, 0.09f, 0.05f, Vector3.One);
        AddMultiMesh("Tarps", tarpMesh, Toon.VertexColored(), tarps, tarpCol, false);
    }

    bool OnRoadOrPad(Vector3 p)
    {
        float fx = p.X - Origin, fz = p.Z - Origin;
        if (fx < 0 || fz < 0 || fx >= N - 1 || fz >= N - 1) return false;
        var c = _col[Idx(Mathf.RoundToInt(fx), Mathf.RoundToInt(fz))];
        return c.G > 0.05f;
    }

    static Basis AlignTo(Vector3 n)
    {
        var axis = Vector3.Up.Cross(n);
        if (axis.LengthSquared() < 1e-6f) return Basis.Identity;
        return new Basis(axis.Normalized(), Vector3.Up.AngleTo(n));
    }

    void BuildSkyline()
    {
        // the city the trash comes from, far off in the haze
        var xfs = new List<Transform3D>();
        var cols = new List<Color>();
        Color[] tones = { new("c9a690"), new("b9978a"), new("d6b59a"), new("a98c88"), new("c2a596") };
        for (int i = 0; i < 260; i++)
        {
            float a = _rng.RandfRange(0, Mathf.Tau);
            float r = _rng.RandfRange(300f, 420f);
            float w = _rng.RandfRange(8f, 22f), d = _rng.RandfRange(8f, 22f);
            float h = _rng.RandfRange(10f, 30f) * (_rng.Randf() < 0.15f ? 2.6f : 1f);
            xfs.Add(new Transform3D(new Basis(Vector3.Up, _rng.RandfRange(0, Mathf.Tau)) * Basis.FromScale(new Vector3(w, h, d)),
                new Vector3(Mathf.Cos(a) * r, h / 2f - 1f, Mathf.Sin(a) * r)));
            cols.Add(tones[_rng.RandiRange(0, tones.Length - 1)]);
        }
        AddMultiMesh("Skyline", new BoxMesh(), Toon.VertexColored(), xfs, cols, false);
    }

    void BuildSmoke()
    {
        var mat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            VertexColorUseAsAlbedo = true,
            AlbedoTexture = SoftDot(),
        };
        int made = 0;
        for (int i = 0; i < 40 && made < 3; i++)
        {
            var p = SurfacePoint(_rng);
            if (p.Y < 12f || OnRoadOrPad(p)) continue;
            made++;
            var smoke = new CpuParticles3D
            {
                Name = "Smoke",
                Amount = 36,
                Lifetime = 16f,
                Preprocess = 16f,
                Position = p,
                Mesh = new QuadMesh { Size = new Vector2(4.5f, 4.5f), Material = mat },
                EmissionShape = CpuParticles3D.EmissionShapeEnum.Sphere,
                EmissionSphereRadius = 1.5f,
                Direction = Vector3.Up,
                Spread = 12f,
                InitialVelocityMin = 1.2f,
                InitialVelocityMax = 2f,
                Gravity = new Vector3(0.45f, 0.08f, 0.2f),
                ScaleAmountMin = 0.8f,
                ScaleAmountMax = 1.4f,
                ScaleAmountCurve = Ramp(0.4f, 3.2f),
                AngleMin = -180f,
                AngleMax = 180f,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            var g = new Gradient();
            g.SetColor(0, new Color(0.62f, 0.58f, 0.55f, 0f));
            g.SetColor(1, new Color(0.8f, 0.76f, 0.72f, 0f));
            g.AddPoint(0.12f, new Color(0.55f, 0.52f, 0.5f, 0.55f));
            g.AddPoint(0.6f, new Color(0.72f, 0.68f, 0.64f, 0.3f));
            smoke.ColorRamp = g;
            _world.AddChild(smoke);
        }
    }

    static Curve Ramp(float from, float to)
    {
        var c = new Curve { MaxValue = Mathf.Max(from, to) };
        c.AddPoint(new Vector2(0, from));
        c.AddPoint(new Vector2(1, to));
        return c;
    }

    static ImageTexture SoftDot()
    {
        const int S = 32;
        var img = Image.CreateEmpty(S, S, false, Image.Format.Rgba8);
        for (int y = 0; y < S; y++)
            for (int x = 0; x < S; x++)
            {
                float dx = (x + 0.5f) / S * 2 - 1, dy = (y + 0.5f) / S * 2 - 1;
                float a = Mathf.Clamp(1f - Mathf.Sqrt(dx * dx + dy * dy), 0f, 1f);
                img.SetPixel(x, y, new Color(1, 1, 1, Mathf.SmoothStep(0f, 1f, a)));
            }
        return ImageTexture.CreateFromImage(img);
    }

    void AddMultiMesh(string name, Mesh mesh, Material mat, List<Transform3D> xfs, List<Color> colors, bool shadows)
    {
        var mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = colors != null,
            Mesh = mesh,
            InstanceCount = xfs.Count,
        };
        for (int i = 0; i < xfs.Count; i++)
        {
            mm.SetInstanceTransform(i, xfs[i]);
            if (colors != null) mm.SetInstanceColor(i, colors[i]);
        }
        _world.AddChild(new MultiMeshInstance3D
        {
            Name = name,
            Multimesh = mm,
            MaterialOverride = mat,
            CastShadow = shadows ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
        });
    }
}

/// <summary>Black kites wheeling over the dump: one MultiMesh, animated on the CPU.</summary>
public partial class BirdFlock : Node3D
{
    public uint Seed { get; set; } = 1;
    [Export] public int Count { get; set; } = 70;

    struct Bird { public Vector3 Centre; public float Radius, Height, Angle, Speed, Phase, FlapRate; }

    Bird[] _birds;
    MultiMesh _mm;
    float _t;

    public override void _Ready()
    {
        var rng = new RandomNumberGenerator { Seed = Seed };
        _birds = new Bird[Count];
        for (int i = 0; i < Count; i++)
        {
            _birds[i] = new Bird
            {
                Centre = new Vector3(rng.RandfRange(-50, 50), 0, rng.RandfRange(-50, 50)),
                Radius = rng.RandfRange(18f, 70f),
                Height = rng.RandfRange(56f, 95f),
                Angle = rng.RandfRange(0, Mathf.Tau),
                Speed = rng.RandfRange(7f, 11f) * (rng.Randf() < 0.5f ? 1 : -1),
                Phase = rng.RandfRange(0, Mathf.Tau),
                FlapRate = rng.RandfRange(5f, 7f),
            };
        }
        _mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = KiteMesh(), InstanceCount = Count };
        AddChild(new MultiMeshInstance3D
        {
            Multimesh = _mm,
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color("3a2b26"),
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            ExtraCullMargin = 200f,
        });
        _Process(0);
    }

    static ArrayMesh KiteMesh()
    {
        // a flat V: nose, tail and two wing tips; flapping scales the tips up and down
        var nose = new Vector3(0, 0, -0.35f);
        var tail = new Vector3(0, 0, 0.55f);
        var l = new Vector3(-1.1f, 1f, 0.15f);
        var r = new Vector3(1.1f, 1f, 0.15f);
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        foreach (var v in new[] { nose, l, tail, nose, tail, r }) st.AddVertex(v);
        st.GenerateNormals();
        return st.Commit();
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        _t += dt;
        for (int i = 0; i < _birds.Length; i++)
        {
            ref var b = ref _birds[i];
            b.Angle += b.Speed / b.Radius * dt;
            float wobble = Mathf.Sin(_t * 0.3f + b.Phase) * 4f;
            var pos = b.Centre + new Vector3(Mathf.Cos(b.Angle) * b.Radius, b.Height + wobble, Mathf.Sin(b.Angle) * b.Radius);
            float dir = Mathf.Sign(b.Speed);
            var tangent = new Vector3(-Mathf.Sin(b.Angle), 0, Mathf.Cos(b.Angle)) * dir;
            var basis = Basis.LookingAt(tangent, Vector3.Up) * new Basis(Vector3.Forward, 0.35f * dir);
            // kites mostly glide: flap in short bursts
            float burst = Mathf.Clamp(Mathf.Sin(_t * 0.5f + b.Phase * 3f) * 3f - 1.5f, 0f, 1f);
            float flap = 0.15f + burst * 0.45f * Mathf.Sin(_t * b.FlapRate + b.Phase);
            _mm.SetInstanceTransform(i, new Transform3D(basis * Basis.FromScale(new Vector3(1f, flap, 1f)), pos));
        }
    }
}
