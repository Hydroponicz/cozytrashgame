using System;
using System.Collections.Generic;
using Godot;

namespace CozyTrash;

public enum TrashAmount { Cozy, Lots, Insane, Ridiculous }

/// <summary>
/// Owns every piece of trash in the level and keeps tens of thousands of them cheap.
///
/// Each piece is a small record. A <b>dormant</b> piece has no node and no physics: it is
/// one instance in a MultiMesh of its variant's merged low-poly mesh. MultiMeshes are
/// split into 40 m regions so off-screen trash is frustum-culled. The pieces nearest
/// the player (plus whatever the tongs are aimed at) are <b>promoted</b> to real,
/// initially sleeping RigidBody3Ds, nearest first, up to <see cref="MaxActive"/>.
/// When they're far away and asleep again they're <b>demoted</b> back where they landed.
///
/// Trash is generated as garbage-truck "blasts" (big mounds, stacked on a height field,
/// with litter sprayed around) plus loose litter. Generation is spread over several
/// physics ticks so a huge amount doesn't freeze the game: you see the trucks "arrive".
/// </summary>
public partial class TrashField : Node3D
{
    public static TrashField Instance { get; private set; }

    /// <summary>Random spot for a loose piece of litter (the landfill supplies this).</summary>
    public Func<RandomNumberGenerator, Vector3> SurfacePoint { get; set; }
    /// <summary>Random spot where a truck tipped a load (mound centre).</summary>
    public Func<RandomNumberGenerator, Vector3> DumpSite { get; set; }
    public Node3D Player { get; set; }
    public ulong Seed { get; set; } = 1;
    public TrashAmount Amount { get; set; } = TrashAmount.Insane;

    [Export] public float ActiveRadius { get; set; } = 9.5f;
    [Export] public int MaxActive { get; set; } = 400;
    [Export] public int PromotionsPerScan { get; set; } = 40;
    /// <summary>Only bodies this close cast shadows (shadow passes are the big cost in heaps).</summary>
    [Export] public float ShadowRadius { get; set; } = 7f;
    /// <summary>Placements per physics tick while generating.</summary>
    [Export] public int GenerationBudget { get; set; } = 1500;

    public static (int blasts, int min, int max, int loose) Preset(TrashAmount a) => a switch
    {
        TrashAmount.Cozy => (8, 150, 250, 3000),
        TrashAmount.Lots => (25, 300, 500, 8000),
        TrashAmount.Ridiculous => (70, 800, 1200, 30000),
        _ => (45, 500, 800, 16000),
    };

    public static readonly string[] AmountNames =
    {
        "Cozy (~4,500)", "Lots (~18,000)", "Insane (~45,000)", "Ridiculous (~100,000, needs a strong GPU)",
    };

    /// <summary>Physics bodies live here (WindSystem iterates it).</summary>
    public Node3D ActiveRoot { get; private set; }

    public int TotalSpawned { get; private set; }
    public int Remaining { get; private set; }
    public int ActiveCount => _active.Count;
    public bool IsGenerating => _jobs.Count > 0;
    public float Tidied => TotalSpawned == 0 ? 0f : 1f - Remaining / (float)TotalSpawned;

    /// <summary>Counts changed (spawned or collected).</summary>
    public event Action Changed;

    const float CellSize = 6f;
    const float RegionSize = 40f;
    const float MaxHeap = 1.4f;
    // dense height field used only while generating: how high trash is already piled
    // above the ground at each spot (relative, so it works on slopes)
    const float HfMin = -135f, HfRes = 0.125f;
    const int HfN = 2160;

    sealed class Rec
    {
        public int Id;
        public TrashVariant V;
        public Transform3D Xf;
        public TrashItem Body;
        public Group G;
        public int Slot = -1;
        public Vector2I Cell;
        public bool Dead, Demoting;
    }

    sealed class Group
    {
        public TrashVariant V;
        public MultiMesh[] Mms;
        public readonly List<Rec> Slots = new();
        public int Capacity;
    }

    readonly record struct Job(Vector3 P, Vector3 Centre, bool InHeap);

    readonly RandomNumberGenerator _rng = new();
    readonly List<Rec> _recs = new();
    readonly List<Rec> _active = new();
    readonly Dictionary<Vector2I, List<Rec>> _grid = new();
    readonly Dictionary<(Vector2I, TrashVariant), Group> _groups = new();
    readonly Dictionary<TrashKind, List<TrashVariant>> _variants = new();
    readonly Queue<Job> _jobs = new();
    readonly List<(float d2, Rec r)> _cand = new();
    readonly List<Rec> _batch = new();
    float[] _hf;
    Node3D _dormantRoot;
    int _tick, _demoteCursor;
    bool _physicsReady;

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
    }

    public override async void _Ready()
    {
        _rng.Seed = Seed;
        ActiveRoot = new Node3D { Name = "Active" };
        AddChild(ActiveRoot);
        _dormantRoot = new Node3D { Name = "Dormant" };
        AddChild(_dormantRoot);

        var vrng = new RandomNumberGenerator { Seed = Seed * 31 + 7 };
        foreach (TrashKind k in Enum.GetValues(typeof(TrashKind)))
            _variants[k] = TrashFactory.BuildVariants(k, vrng);

        var (blasts, min, max, loose) = Preset(Amount);
        // one mound right where the player starts, so the first grab is seconds away
        if (Player != null)
            QueueBlast(Player.GlobalPosition + new Vector3(3.5f, 0, -5f), _rng.RandiRange(min, max) / 2);
        for (int i = 0; i < blasts; i++)
            QueueBlast(PickBlastCentre(10f), _rng.RandiRange(min, max));
        for (int i = 0; i < loose; i++)
            _jobs.Enqueue(new Job(RandomSurfacePoint(), Vector3.Zero, false));

        // let the landfill's static colliders register before raycasting onto them
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        _physicsReady = true;
    }

    // ================================================================== generation

    /// <summary>"A garbage truck hit a pothole." Queues more mounds away from the player.</summary>
    public int DumpTruckload(int blasts = 2)
    {
        var (_, min, max, _) = Preset(Amount);
        int n = 0;
        for (int i = 0; i < blasts; i++)
        {
            int c = _rng.RandiRange(min, max);
            QueueBlast(PickBlastCentre(16f), c);
            n += c;
        }
        return n;
    }

    void QueueBlast(Vector3 centre, int count)
    {
        float dirA = _rng.RandfRange(0, Mathf.Tau);
        var dir = new Vector2(Mathf.Cos(dirA), Mathf.Sin(dirA));
        var side = new Vector2(-dir.Y, dir.X);
        float spread = Mathf.Clamp(Mathf.Sqrt(count / 150f), 1f, 2.6f); // bigger loads, wider mounds
        for (int i = 0; i < count; i++)
        {
            Vector2 off;
            bool heap = _rng.Randf() < 0.65f;
            if (heap)
            {
                off = dir * (float)_rng.Randfn(0, 1.4f * spread) + side * (float)_rng.Randfn(0, 0.9f * spread);
            }
            else
            {
                float dist = 1.5f * spread + Mathf.Min(-Mathf.Log(1f - _rng.Randf() * 0.999f) * 4f * spread, 18f);
                float a = dirA + (float)_rng.Randfn(0, 0.9f);
                if (_rng.Randf() < 0.25f) a += Mathf.Pi;
                off = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * dist;
            }
            _jobs.Enqueue(new Job(centre + new Vector3(off.X, 0, off.Y), centre, heap));
        }
    }

    void RunJobs()
    {
        _hf ??= new float[HfN * HfN];
        _batch.Clear();
        for (int n = 0; n < GenerationBudget && _jobs.Count > 0; n++)
        {
            var job = _jobs.Dequeue();
            var v = PickVariant();
            var p = job.P;
            // if the mound is already tall here, slide outward and try again
            for (int attempt = 0; attempt < (job.InHeap ? 6 : 1); attempt++)
            {
                var r = TryPlace(p, v, out bool tooHigh);
                if (r != null) { _batch.Add(r); break; }
                if (!tooHigh) break;
                var outward = p - job.Centre;
                outward.Y = 0;
                if (outward.LengthSquared() < 0.0001f) outward = new Vector3(_rng.RandfRange(-1, 1), 0, _rng.RandfRange(-1, 1));
                p += outward.Normalized() * 0.35f;
            }
        }
        AddRecords(_batch);
        if (_jobs.Count == 0)
        {
            _hf = null; // free the height field (~10 MB)
            GD.Print($"[TrashField] {TotalSpawned} pieces of trash in {_groups.Count} MultiMeshes");
            Changed?.Invoke();
        }
    }

    Vector3 PickBlastCentre(float minPlayerDistance)
    {
        for (int i = 0; i < 20; i++)
        {
            var p = DumpSite?.Invoke(_rng) ?? RandomSurfacePoint();
            if (Player != null && p.DistanceTo(Player.GlobalPosition) < minPlayerDistance) continue;
            return p;
        }
        return DumpSite?.Invoke(_rng) ?? RandomSurfacePoint();
    }

    Vector3 RandomSurfacePoint() => SurfacePoint?.Invoke(_rng) ?? Vector3.Zero;

    TrashVariant PickVariant()
    {
        var list = _variants[TrashCatalog.PickWeighted(_rng)];
        return list[_rng.RandiRange(0, list.Count - 1)];
    }

    static int HfIndex(int x, int z) => (x < 0 || z < 0 || x >= HfN || z >= HfN) ? -1 : z * HfN + x;

    /// <summary>Find a resting transform on the ground (or on top of a mound) at p.</summary>
    Rec TryPlace(Vector3 p, TrashVariant v, out bool tooHigh)
    {
        tooHigh = false;
        var space = GetWorld3D().DirectSpaceState;
        var q = PhysicsRayQueryParameters3D.Create(new Vector3(p.X, 120f, p.Z), new Vector3(p.X, -5f, p.Z), Layers.World);
        var hit = space.IntersectRay(q);
        if (hit.Count == 0) return null;
        var ground = hit["position"].AsVector3();
        var normal = hit["normal"].AsVector3();
        // only the landfill surface or the plain (not trucks, the kiosk...), and not cliffs
        if (hit["collider"].AsGodotObject() is not Node gn || !gn.IsInGroup("ground") || normal.Y < 0.55f) return null;

        var pose = v.PickPose(_rng);
        int rc = Mathf.Max(1, Mathf.CeilToInt(pose.Footprint / HfRes));
        int cx = Mathf.FloorToInt((p.X - HfMin) / HfRes), cz = Mathf.FloorToInt((p.Z - HfMin) / HfRes);
        float pile = 0f;
        for (int x = -rc; x <= rc; x++)
            for (int z = -rc; z <= rc; z++)
            {
                if (x * x + z * z > rc * rc) continue;
                int i = HfIndex(cx + x, cz + z);
                if (i >= 0) pile = Mathf.Max(pile, _hf[i]);
            }
        if (pile > MaxHeap) { tooHigh = true; return null; }
        float baseY = ground.Y + pile;

        float top = pile + pose.Lift * 2f * 0.9f;
        for (int x = -rc; x <= rc; x++)
            for (int z = -rc; z <= rc; z++)
            {
                if (x * x + z * z > rc * rc) continue;
                int i = HfIndex(cx + x, cz + z);
                if (i >= 0) _hf[i] = Mathf.Max(_hf[i], top);
            }

        float yaw = _rng.RandfRange(0, Mathf.Tau);
        float roll = _rng.RandfRange(0, Mathf.Tau);
        var axis = new Vector3(_rng.RandfRange(-1, 1), 0, _rng.RandfRange(-1, 1));
        axis = axis.LengthSquared() < 0.0001f ? Vector3.Right : axis.Normalized();
        // things on a mound lie at messier angles than things on flat ground
        var tilt = new Basis(axis, pile > 0.02f ? _rng.RandfRange(0f, 0.4f) : _rng.RandfRange(0f, 0.08f));
        // lie along the slope
        var slope = Basis.Identity;
        var sAxis = Vector3.Up.Cross(normal);
        if (sAxis.LengthSquared() > 1e-6f) slope = new Basis(sAxis.Normalized(), Vector3.Up.AngleTo(normal));
        var basis = slope * tilt * new Basis(Vector3.Up, yaw) * pose.Basis * new Basis(Vector3.Up, roll);
        return new Rec { V = v, Xf = new Transform3D(basis.Orthonormalized(), new Vector3(p.X, baseY, p.Z) + normal * pose.Lift) };
    }

    void AddRecords(List<Rec> recs)
    {
        if (recs.Count == 0) return;
        // grow each multimesh once per batch instead of once per item
        var need = new Dictionary<Group, int>();
        foreach (var r in recs)
        {
            var g = GetGroup(r.V, r.Xf.Origin);
            need[g] = (need.TryGetValue(g, out var n) ? n : 0) + 1;
        }
        foreach (var (g, n) in need) EnsureCapacity(g, g.Slots.Count + n);
        foreach (var r in recs)
        {
            r.Id = _recs.Count;
            _recs.Add(r);
            r.Cell = CellOf(r.Xf.Origin);
            GridAdd(r);
            AddDormant(r);
        }
        TotalSpawned += recs.Count;
        Remaining += recs.Count;
        Changed?.Invoke();
    }

    // ================================================================== multimesh groups

    static Vector2I RegionOf(Vector3 p) => new(Mathf.FloorToInt(p.X / RegionSize), Mathf.FloorToInt(p.Z / RegionSize));

    Group GetGroup(TrashVariant v, Vector3 pos)
    {
        var key = (RegionOf(pos), v);
        if (_groups.TryGetValue(key, out var g)) return g;
        var parts = v.DormantParts;
        g = new Group { V = v, Mms = new MultiMesh[parts.Count] };
        for (int i = 0; i < parts.Count; i++)
        {
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = parts[i].Mesh };
            g.Mms[i] = mm;
            // no ink outline on trash: everything here can be picked up
            var mat = Toon.NoOutline(parts[i].Material);
            if (mat == null && parts[i].Mesh != null && parts[i].Mesh.GetSurfaceCount() > 0)
                mat = Toon.NoOutline(parts[i].Mesh.SurfaceGetMaterial(0));
            _dormantRoot.AddChild(new MultiMeshInstance3D
            {
                Name = $"{v.Kind}_{v.Index}_{key.Item1.X}_{key.Item1.Y}_{i}",
                Multimesh = mm,
                MaterialOverride = mat,
                // dormant trash is small and mostly far away: keep it out of the shadow maps
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
        }
        _groups[key] = g;
        return g;
    }

    void EnsureCapacity(Group g, int need)
    {
        if (need <= g.Capacity) return;
        int cap = Math.Max(need + 16, Math.Max(32, g.Capacity * 2));
        g.Capacity = cap;
        foreach (var mm in g.Mms) mm.InstanceCount = cap; // resets the buffer...
        for (int s = 0; s < g.Slots.Count; s++) WriteSlot(g, s); // ...so rewrite it
        SetVisible(g);
    }

    void WriteSlot(Group g, int slot)
    {
        var xf = g.Slots[slot].Xf;
        var parts = g.V.DormantParts;
        for (int i = 0; i < g.Mms.Length; i++)
            g.Mms[i].SetInstanceTransform(slot, xf * parts[i].Local);
    }

    static void SetVisible(Group g)
    {
        foreach (var mm in g.Mms) mm.VisibleInstanceCount = g.Slots.Count;
    }

    void AddDormant(Rec r)
    {
        var g = GetGroup(r.V, r.Xf.Origin);
        EnsureCapacity(g, g.Slots.Count + 1);
        r.G = g;
        r.Slot = g.Slots.Count;
        g.Slots.Add(r);
        WriteSlot(g, r.Slot);
        SetVisible(g);
    }

    static void RemoveDormant(Rec r)
    {
        if (r.Slot < 0 || r.G == null) return;
        var g = r.G;
        int last = g.Slots.Count - 1;
        if (r.Slot != last)
        {
            var moved = g.Slots[last];
            g.Slots[r.Slot] = moved;
            moved.Slot = r.Slot;
            var parts = g.V.DormantParts;
            for (int i = 0; i < g.Mms.Length; i++)
                g.Mms[i].SetInstanceTransform(moved.Slot, moved.Xf * parts[i].Local);
        }
        g.Slots.RemoveAt(last);
        r.Slot = -1;
        r.G = null;
        SetVisible(g);
    }

    // ================================================================== spatial grid

    static Vector2I CellOf(Vector3 p) => new(Mathf.FloorToInt(p.X / CellSize), Mathf.FloorToInt(p.Z / CellSize));

    void GridAdd(Rec r)
    {
        if (!_grid.TryGetValue(r.Cell, out var list)) _grid[r.Cell] = list = new List<Rec>();
        list.Add(r);
    }

    void GridRemove(Rec r)
    {
        if (_grid.TryGetValue(r.Cell, out var list)) list.Remove(r);
    }

    /// <summary>Wake bodies around a point (e.g. when something is pulled out of a mound).</summary>
    public void WakeAround(Vector3 p, float radius)
    {
        float r2 = radius * radius;
        foreach (var r in _active)
            if (r.Body != null && IsInstanceValid(r.Body) && !r.Body.IsHeld && r.Body.GlobalPosition.DistanceSquaredTo(p) < r2)
                r.Body.Sleeping = false;
    }

    /// <summary>
    /// Finds the dormant piece closest to the aim ray and promotes it, so the tongs can
    /// grab anything in reach even inside a mound bigger than the active budget.
    /// </summary>
    public TrashItem PromoteAlongRay(Vector3 from, Vector3 dir, float maxDist, float tolerance = 0.14f)
    {
        var to = from + dir * maxDist;
        int c0x = Mathf.FloorToInt((Mathf.Min(from.X, to.X) - 0.5f) / CellSize), c1x = Mathf.FloorToInt((Mathf.Max(from.X, to.X) + 0.5f) / CellSize);
        int c0z = Mathf.FloorToInt((Mathf.Min(from.Z, to.Z) - 0.5f) / CellSize), c1z = Mathf.FloorToInt((Mathf.Max(from.Z, to.Z) + 0.5f) / CellSize);
        Rec best = null;
        float bestT = float.MaxValue;
        for (int cx = c0x; cx <= c1x; cx++)
            for (int cz = c0z; cz <= c1z; cz++)
            {
                if (!_grid.TryGetValue(new Vector2I(cx, cz), out var list)) continue;
                foreach (var r in list)
                {
                    if (r.Body != null || r.Dead) continue;
                    var rel = r.Xf.Origin - from;
                    float t = rel.Dot(dir);
                    if (t <= 0 || t > maxDist || t >= bestT) continue;
                    float tol = tolerance + r.V.Radius;
                    if ((rel - dir * t).LengthSquared() > tol * tol) continue;
                    best = r;
                    bestT = t;
                }
            }
        if (best == null) return null;
        if (_active.Count >= MaxActive)
        {
            int fi = FarthestSleeping(Player?.GlobalPosition ?? from, out _);
            if (fi < 0) return null;
            Demote(_active[fi]);
            SwapRemoveActive(fi);
        }
        Promote(best);
        return best.Body;
    }

    // ================================================================== promote / demote

    public override void _PhysicsProcess(double delta)
    {
        if (!_physicsReady) return;
        if (_jobs.Count > 0) RunJobs();
        if (Player == null) return;
        _tick++;
        var pp = Player.GlobalPosition;
        if (_tick % 4 == 0) PromoteNearest(pp);
        DemoteSlice(pp, 48);
    }

    void PromoteNearest(Vector3 pp)
    {
        float r2 = ActiveRadius * ActiveRadius;
        int c0x = Mathf.FloorToInt((pp.X - ActiveRadius) / CellSize), c1x = Mathf.FloorToInt((pp.X + ActiveRadius) / CellSize);
        int c0z = Mathf.FloorToInt((pp.Z - ActiveRadius) / CellSize), c1z = Mathf.FloorToInt((pp.Z + ActiveRadius) / CellSize);
        _cand.Clear();
        for (int cx = c0x; cx <= c1x; cx++)
            for (int cz = c0z; cz <= c1z; cz++)
            {
                if (!_grid.TryGetValue(new Vector2I(cx, cz), out var list)) continue;
                foreach (var r in list)
                {
                    if (r.Body != null || r.Dead) continue;
                    var d = r.Xf.Origin - pp;
                    float d2 = d.X * d.X + d.Z * d.Z;
                    if (d2 <= r2) _cand.Add((d2, r));
                }
            }
        if (_cand.Count == 0) return;
        _cand.Sort((a, b) => a.d2.CompareTo(b.d2));

        int budget = PromotionsPerScan;
        foreach (var (d2, r) in _cand)
        {
            if (budget-- <= 0) break;
            if (_active.Count >= MaxActive)
            {
                // full: swap out the farthest sleeping body if this piece is clearly closer
                int fi = FarthestSleeping(pp, out float fd2);
                if (fi < 0 || Mathf.Sqrt(fd2) < Mathf.Sqrt(d2) + 0.75f) break;
                Demote(_active[fi]);
                SwapRemoveActive(fi);
            }
            Promote(r);
        }
    }

    int FarthestSleeping(Vector3 pp, out float bestD2)
    {
        int best = -1;
        bestD2 = -1;
        for (int i = 0; i < _active.Count; i++)
        {
            var b = _active[i].Body;
            if (b == null || !IsInstanceValid(b) || !b.Sleeping || b.IsHeld || b.IsCollecting || b.Claimed) continue;
            var d = b.GlobalPosition - pp;
            float d2 = d.X * d.X + d.Z * d.Z;
            if (d2 > bestD2) { bestD2 = d2; best = i; }
        }
        return best;
    }

    void Promote(Rec r)
    {
        RemoveDormant(r);
        var body = TrashFactory.CreateBody(r.V);
        body.FieldId = r.Id;
        body.Sleeping = true;   // mounds stay put until something disturbs them
        body.Transform = r.Xf;
        body.Collected += OnCollected;
        body.TreeExiting += () => OnBodyExiting(r);
        ActiveRoot.AddChild(body);
        body.Sleeping = true;
        r.Body = body;
        _active.Add(r);
    }

    void DemoteSlice(Vector3 pp, int count)
    {
        float far = ActiveRadius + 2.5f;
        float far2 = far * far;
        float sh2 = ShadowRadius * ShadowRadius;
        for (int n = 0; n < count && _active.Count > 0; n++)
        {
            if (_demoteCursor >= _active.Count) _demoteCursor = 0;
            var r = _active[_demoteCursor];
            var b = r.Body;
            if (b == null || !IsInstanceValid(b) || r.Dead)
            {
                SwapRemoveActive(_demoteCursor);
                continue;
            }
            var d = b.GlobalPosition - pp;
            float dist2 = d.X * d.X + d.Z * d.Z;
            b.SetCastShadows(dist2 < sh2 || b.IsHeld);
            if (dist2 > far2 && b.Sleeping && !b.IsHeld && !b.IsCollecting && !b.Claimed)
            {
                Demote(r);
                SwapRemoveActive(_demoteCursor);
                continue;
            }
            _demoteCursor++;
        }
    }

    void SwapRemoveActive(int i)
    {
        int last = _active.Count - 1;
        _active[i] = _active[last];
        _active.RemoveAt(last);
    }

    void Demote(Rec r)
    {
        var b = r.Body;
        r.Demoting = true;
        b.Collected -= OnCollected;
        r.Xf = b.GlobalTransform;
        var cell = CellOf(r.Xf.Origin);
        if (cell != r.Cell)
        {
            GridRemove(r);
            r.Cell = cell;
            GridAdd(r);
        }
        b.QueueFree();
        r.Body = null;
        AddDormant(r);
        r.Demoting = false;
    }

    void OnCollected(TrashItem t)
    {
        if (t.FieldId < 0 || t.FieldId >= _recs.Count) return;
        Kill(_recs[t.FieldId]);
    }

    void OnBodyExiting(Rec r)
    {
        // left the tree without being demoted or collected (e.g. fell out of the world)
        if (!r.Demoting && !r.Dead && r.Body != null && r.Body.IsQueuedForDeletion()) Kill(r);
    }

    void Kill(Rec r)
    {
        if (r.Dead) return;
        r.Dead = true;
        GridRemove(r);
        RemoveDormant(r);
        Remaining--;
        Changed?.Invoke();
    }
}
