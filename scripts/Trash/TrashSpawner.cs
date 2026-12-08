using System.Collections.Generic;
using Godot;

namespace CozyTrash;

/// <summary>A rectangle on the ground where trash may appear (local XZ, centred).</summary>
public readonly record struct SpawnArea(Transform3D Xform, Vector2 HalfSize, float Weight);

/// <summary>Scatters trash around the block and slowly tops it back up.</summary>
public partial class TrashSpawner : Node3D
{
    public List<SpawnArea> Areas { get; set; } = new();
    public Node3D Player { get; set; }
    public int InitialCount { get; set; } = 70;
    public int MaxCount { get; set; } = 85;
    public float RespawnInterval { get; set; } = 3.5f;

    readonly RandomNumberGenerator _rng = new();
    double _timer;
    bool _ready;

    public int Count
    {
        get
        {
            int n = 0;
            foreach (var c in GetChildren())
                if (c is TrashItem t && !t.IsCollecting) n++;
            return n;
        }
    }

    public override async void _Ready()
    {
        _rng.Randomize();
        // Let static colliders register before we raycast for ground height.
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        for (int i = 0; i < InitialCount; i++) TrySpawn(minPlayerDistance: 2.5f);
        _ready = true;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (!_ready) return;
        _timer -= delta;
        if (_timer > 0) return;
        _timer = RespawnInterval;
        if (Count < MaxCount) TrySpawn(minPlayerDistance: 12f);
    }

    public TrashItem TrySpawn(float minPlayerDistance)
    {
        if (Areas.Count == 0) return null;
        for (int attempt = 0; attempt < 12; attempt++)
        {
            var area = PickArea();
            var local = new Vector3(_rng.RandfRange(-area.HalfSize.X, area.HalfSize.X), 0, _rng.RandfRange(-area.HalfSize.Y, area.HalfSize.Y));
            var p = area.Xform * local;
            if (Player != null && p.DistanceTo(Player.GlobalPosition) < minPlayerDistance) continue;

            var space = GetWorld3D().DirectSpaceState;
            var q = PhysicsRayQueryParameters3D.Create(p + Vector3.Up * 6f, p + Vector3.Down * 1f, Layers.World);
            var hit = space.IntersectRay(q);
            if (hit.Count == 0) continue;
            var normal = hit["normal"].AsVector3();
            var pos = hit["position"].AsVector3();
            if (normal.Y < 0.9f || pos.Y > 0.6f) continue; // landed on a bench, roof, fountain...

            var kind = TrashCatalog.PickWeighted(_rng);
            var item = TrashFactory.Create(kind, _rng);
            AddChild(item);
            item.GlobalPosition = pos + Vector3.Up * 0.15f;
            item.Rotation = new Vector3(_rng.RandfRange(-Mathf.Pi, Mathf.Pi), _rng.RandfRange(-Mathf.Pi, Mathf.Pi), _rng.RandfRange(-Mathf.Pi, Mathf.Pi));
            return item;
        }
        return null;
    }

    SpawnArea PickArea()
    {
        float total = 0;
        foreach (var a in Areas) total += a.Weight;
        float r = _rng.Randf() * total;
        foreach (var a in Areas)
        {
            r -= a.Weight;
            if (r <= 0) return a;
        }
        return Areas[^1];
    }
}
