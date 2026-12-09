using System;
using System.Collections.Generic;
using Godot;

namespace CozyTrash;

/// <summary>A rectangle on the ground where trash may appear (local XZ, centred).</summary>
public readonly record struct SpawnArea(Transform3D Xform, Vector2 HalfSize, float Weight);

/// <summary>
/// Owns every piece of trash in the level and keeps thousands of them cheap.
///
/// Each piece is a lightweight record. Far from the player a piece is "dormant": it has
/// no node and no physics body, and is drawn through one shared MultiMesh per
/// variant part (a few dozen draw calls in total, no matter how much trash exists).
/// Within <see cref="ActiveRadius"/> of the player it is "promoted" to a real
/// RigidBody3D you can grab and kick. Once it is far away again and asleep, it is
/// "demoted" back into the MultiMesh where it came to rest. Bodies start asleep, so
/// heaps cost almost nothing until you disturb them.
///
/// Trash is generated as garbage-truck "blasts" (big heaps with a spray of litter
/// around them) plus loose litter everywhere. Heaps stack on a little height field
/// so pieces rest on top of each other instead of overlapping.
/// </summary>
public partial class TrashField : Node3D
{
    public List<SpawnArea> Areas { get; set; } = new();
    public Node3D Player { get; set; }
    public ulong Seed { get; set; } = 1;

    [Export] public int BlastCount { get; set; } = 14;
    [Export] public int MinPerBlast { get; set; } = 90;
    [Export] public int MaxPerBlast { get; set; } = 170;
    [Export] public int LooseLitter { get; set; } = 1200;
    [Export] public float ActiveRadius { get; set; } = 9.5f;
    [Export] public int MaxActive { get; set; } = 380;
    [Export] public int PromotionsPerScan { get; set; } = 40;
    /// <summary>Only bodies this close cast shadows (shadow passes are the big cost in heaps).</summary>
    [Export] public float ShadowRadius { get; set; } = 7f;

    /// <summary>Physics bodies live here (WindSystem iterates it).</summary>
    public Node3D ActiveRoot { get; private set; }

    public int TotalSpawned { get; private set; }
    public int Remaining { get; private set; }
    public int ActiveCount => _active.Count;
    public float Tidied => TotalSpawned == 0 ? 0f : 1f - Remaining / (float)TotalSpawned;
    public bool IsGenerated { get; private set; }

    /// <summary>Counts changed (spawned or collected).</summary>
    public event Action Changed;

    const float CellSize = 6f;
    const float HeightCell = 0.08f;
    const float MaxHeap = 0.9f;

    sealed class Rec
    {
        public int Id;
        public TrashVariant V;
        public Transform3D Xf;
        public TrashItem Body;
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

    readonly RandomNumberGenerator _rng = new();
    readonly List<Rec> _recs = new();
    readonly List<Rec> _active = new();
    readonly Dictionary<Vector2I, List<Rec>> _grid = new();
    readonly Dictionary<TrashVariant, Group> _groups = new();
    readonly Dictionary<TrashKind, List<TrashVariant>> _variants = new();
    readonly Dictionary<Vector2I, float> _height = new();
    Node3D _dormantRoot;
    int _tick, _demoteCursor;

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

        // let the city's static colliders register before we raycast onto them
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);

        var start = new List<Rec>();
        // one heap right where the player starts, so the first grab is seconds away
        if (Player != null)
            Blast(Player.GlobalPosition + new Vector3(3.5f, 0, -5f), start, _rng.RandiRange(MinPerBlast, MaxPerBlast));
        for (int i = 0; i < BlastCount; i++)
            Blast(PickBlastCentre(minPlayerDistance: 10f), start, _rng.RandiRange(MinPerBlast, MaxPerBlast));
        for (int i = 0; i < LooseLitter; i++)
            if (TryPlace(RandomAreaPoint(), PickVariant()) is { } r) start.Add(r);

        AddRecords(start);
        _height.Clear();
        IsGenerated = true;
        GD.Print($"[TrashField] {TotalSpawned} pieces of trash, {_groups.Count} variant groups");
    }

    // ================================================================== generation

    /// <summary>"A garbage truck hit a pothole." Adds more heaps away from the player.</summary>
    public int DumpTruckload(int blasts = 2)
    {
        if (!IsGenerated) return 0;
        var recs = new List<Rec>();
        for (int i = 0; i < blasts; i++)
            Blast(PickBlastCentre(minPlayerDistance: 16f), recs, _rng.RandiRange(MinPerBlast, MaxPerBlast));
        AddRecords(recs);
        _height.Clear();
        return recs.Count;
    }

    void Blast(Vector3 centre, List<Rec> into, int count)
    {
        float dirA = _rng.RandfRange(0, Mathf.Tau);
        var dir = new Vector2(Mathf.Cos(dirA), Mathf.Sin(dirA));
        var side = new Vector2(-dir.Y, dir.X);
        for (int i = 0; i < count; i++)
        {
            Vector2 off;
            if (_rng.Randf() < 0.6f)
            {
                // the heap: a squashed gaussian, longer along the "truck" direction
                off = dir * (float)_rng.Randfn(0, 1.4f) + side * (float)_rng.Randfn(0, 0.9f);
            }
            else
            {
                // the spray: flung outward, mostly ahead of the truck
                float dist = 1.5f + Mathf.Min(-Mathf.Log(1f - _rng.Randf() * 0.999f) * 4f, 14f);
                float a = dirA + (float)_rng.Randfn(0, 0.9f);
                if (_rng.Randf() < 0.25f) a += Mathf.Pi;
                off = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * dist;
            }
            var p = centre + new Vector3(off.X, 0, off.Y);
            if (TryPlace(p, PickVariant()) is { } r) into.Add(r);
        }
    }

    Vector3 PickBlastCentre(float minPlayerDistance)
    {
        Vector3 best = RandomAreaPoint();
        for (int i = 0; i < 20; i++)
        {
            var p = RandomAreaPoint();
            if (Player != null && p.DistanceTo(Player.GlobalPosition) < minPlayerDistance) continue;
            return p;
        }
        return best;
    }

    Vector3 RandomAreaPoint()
    {
        if (Areas.Count == 0) return Vector3.Zero;
        float total = 0;
        foreach (var a in Areas) total += a.Weight;
        float r = _rng.Randf() * total;
        var area = Areas[^1];
        foreach (var a in Areas)
        {
            r -= a.Weight;
            if (r <= 0) { area = a; break; }
        }
        return area.Xform * new Vector3(_rng.RandfRange(-area.HalfSize.X, area.HalfSize.X), 0, _rng.RandfRange(-area.HalfSize.Y, area.HalfSize.Y));
    }

    TrashVariant PickVariant()
    {
        var list = _variants[TrashCatalog.PickWeighted(_rng)];
        return list[_rng.RandiRange(0, list.Count - 1)];
    }

    /// <summary>Find a resting transform on the ground (or on top of a heap) at p.</summary>
    Rec TryPlace(Vector3 p, TrashVariant v)
    {
        var space = GetWorld3D().DirectSpaceState;
        var q = PhysicsRayQueryParameters3D.Create(new Vector3(p.X, 30f, p.Z), new Vector3(p.X, -1f, p.Z), Layers.World);
        var hit = space.IntersectRay(q);
        if (hit.Count == 0) return null;
        var ground = hit["position"].AsVector3();
        // only walkable ground: not roofs, benches, bins, the fountain...
        if (hit["normal"].AsVector3().Y < 0.9f || ground.Y > 0.3f) return null;

        var pose = v.PickPose(_rng);
        int rc = Mathf.CeilToInt(pose.Footprint / HeightCell);
        int cx = Mathf.FloorToInt(p.X / HeightCell), cz = Mathf.FloorToInt(p.Z / HeightCell);
        float baseY = ground.Y;
        for (int x = -rc; x <= rc; x++)
            for (int z = -rc; z <= rc; z++)
            {
                if (x * x + z * z > rc * rc) continue;
                if (_height.TryGetValue(new Vector2I(cx + x, cz + z), out var h)) baseY = Mathf.Max(baseY, h);
            }
        if (baseY - ground.Y > MaxHeap) return null;

        float top = baseY + pose.Lift * 2f * 0.9f;
        for (int x = -rc; x <= rc; x++)
            for (int z = -rc; z <= rc; z++)
            {
                if (x * x + z * z > rc * rc) continue;
                var key = new Vector2I(cx + x, cz + z);
                _height[key] = Mathf.Max(_height.TryGetValue(key, out var h) ? h : 0f, top);
            }

        float yaw = _rng.RandfRange(0, Mathf.Tau);
        float roll = _rng.RandfRange(0, Mathf.Tau);
        var axis = new Vector3(_rng.RandfRange(-1, 1), 0, _rng.RandfRange(-1, 1));
        axis = axis.LengthSquared() < 0.0001f ? Vector3.Right : axis.Normalized();
        // things on a heap lie at messier angles than things on flat ground
        var tilt = new Basis(axis, baseY > ground.Y + 0.02f ? _rng.RandfRange(0f, 0.35f) : _rng.RandfRange(0f, 0.08f));
        var basis = tilt * new Basis(Vector3.Up, yaw) * pose.Basis * new Basis(Vector3.Up, roll);
        return new Rec { V = v, Xf = new Transform3D(basis.Orthonormalized(), new Vector3(p.X, baseY + pose.Lift, p.Z)) };
    }

    void AddRecords(List<Rec> recs)
    {
        // size the multimesh buffers once instead of growing them one by one
        var need = new Dictionary<TrashVariant, int>();
        foreach (var r in recs) need[r.V] = (need.TryGetValue(r.V, out var n) ? n : 0) + 1;
        foreach (var (v, n) in need)
        {
            var g = GetGroup(v);
            EnsureCapacity(g, g.Slots.Count + n + 16);
        }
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

    Group GetGroup(TrashVariant v)
    {
        if (_groups.TryGetValue(v, out var g)) return g;
        g = new Group { V = v, Mms = new MultiMesh[v.Parts.Count] };
        for (int i = 0; i < v.Parts.Count; i++)
        {
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = v.Parts[i].Mesh };
            g.Mms[i] = mm;
            _dormantRoot.AddChild(new MultiMeshInstance3D
            {
                Name = $"{v.Kind}_{v.Index}_{i}",
                Multimesh = mm,
                MaterialOverride = v.Parts[i].Material,
                // dormant trash is tiny and far-ish away: skip it in the shadow maps
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
        }
        _groups[v] = g;
        return g;
    }

    void EnsureCapacity(Group g, int need)
    {
        if (need <= g.Capacity) return;
        int cap = Math.Max(need, Math.Max(64, g.Capacity * 2));
        g.Capacity = cap;
        foreach (var mm in g.Mms) mm.InstanceCount = cap; // resets the buffer...
        for (int s = 0; s < g.Slots.Count; s++) WriteSlot(g, s); // ...so rewrite it
        SetVisible(g);
    }

    void WriteSlot(Group g, int slot)
    {
        var xf = g.Slots[slot].Xf;
        for (int i = 0; i < g.Mms.Length; i++)
            g.Mms[i].SetInstanceTransform(slot, xf * g.V.Parts[i].Local);
    }

    void SetVisible(Group g)
    {
        foreach (var mm in g.Mms) mm.VisibleInstanceCount = g.Slots.Count;
    }

    void AddDormant(Rec r)
    {
        var g = GetGroup(r.V);
        EnsureCapacity(g, g.Slots.Count + 1);
        r.Slot = g.Slots.Count;
        g.Slots.Add(r);
        WriteSlot(g, r.Slot);
        SetVisible(g);
    }

    void RemoveDormant(Rec r)
    {
        if (r.Slot < 0) return;
        var g = _groups[r.V];
        int last = g.Slots.Count - 1;
        if (r.Slot != last)
        {
            var moved = g.Slots[last];
            g.Slots[r.Slot] = moved;
            moved.Slot = r.Slot;
            WriteSlot(g, moved.Slot);
        }
        g.Slots.RemoveAt(last);
        r.Slot = -1;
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

    /// <summary>Wake bodies around a point (e.g. when something is pulled out of a heap).</summary>
    public void WakeAround(Vector3 p, float radius)
    {
        float r2 = radius * radius;
        foreach (var r in _active)
            if (r.Body != null && IsInstanceValid(r.Body) && !r.Body.IsHeld && r.Body.GlobalPosition.DistanceSquaredTo(p) < r2)
                r.Body.Sleeping = false;
    }

    // ================================================================== promote / demote

    public override void _PhysicsProcess(double delta)
    {
        if (!IsGenerated || Player == null) return;
        _tick++;
        var pp = Player.GlobalPosition;

        if (_tick % 3 == 0) PromoteAround(pp);
        DemoteSlice(pp, 48);
    }

    void PromoteAround(Vector3 pp)
    {
        if (_active.Count >= MaxActive) return;
        float r2 = ActiveRadius * ActiveRadius;
        int c0x = Mathf.FloorToInt((pp.X - ActiveRadius) / CellSize), c1x = Mathf.FloorToInt((pp.X + ActiveRadius) / CellSize);
        int c0z = Mathf.FloorToInt((pp.Z - ActiveRadius) / CellSize), c1z = Mathf.FloorToInt((pp.Z + ActiveRadius) / CellSize);
        int budget = PromotionsPerScan;
        for (int cx = c0x; cx <= c1x; cx++)
            for (int cz = c0z; cz <= c1z; cz++)
            {
                if (!_grid.TryGetValue(new Vector2I(cx, cz), out var list)) continue;
                foreach (var r in list)
                {
                    if (r.Body != null || r.Dead) continue;
                    var d = r.Xf.Origin - pp;
                    if (d.X * d.X + d.Z * d.Z > r2) continue;
                    Promote(r);
                    if (--budget <= 0 || _active.Count >= MaxActive) return;
                }
            }
    }

    void Promote(Rec r)
    {
        RemoveDormant(r);
        var body = TrashFactory.CreateBody(r.V);
        body.FieldId = r.Id;
        body.Sleeping = true;   // heaps stay put until something disturbs them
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
            bool farAway = dist2 > far2;
            b.SetCastShadows(dist2 < ShadowRadius * ShadowRadius || b.IsHeld);
            if (farAway && b.Sleeping && !b.IsHeld && !b.IsCollecting && !b.Claimed)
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
        // body left the tree without being demoted or collected (e.g. fell out of the world)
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
