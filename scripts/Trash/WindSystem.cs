using Godot;

namespace CozyTrash;

/// <summary>Occasional soft gusts that tumble light trash (bags, wrappers) around.</summary>
public partial class WindSystem : Node
{
    public Node3D TrashRoot { get; set; }
    public Node3D Player { get; set; }

    readonly RandomNumberGenerator _rng = new();
    double _untilGust = 6;
    double _gustLeft;
    double _gustLength;
    Vector3 _dir;
    float _strength;

    public Vector3 CurrentWind => _gustLeft > 0
        ? _dir * _strength * Mathf.Sin((float)(1 - _gustLeft / _gustLength) * Mathf.Pi)
        : Vector3.Zero;

    public override void _Ready() => _rng.Randomize();

    public override void _PhysicsProcess(double delta)
    {
        if (_gustLeft > 0)
        {
            _gustLeft -= delta;
            var wind = CurrentWind;
            if (TrashRoot == null) return;
            foreach (var c in TrashRoot.GetChildren())
            {
                if (c is not TrashItem t || t.IsHeld || t.IsCollecting || t.Info.WindFactor <= 0) continue;
                if (Player != null && t.GlobalPosition.DistanceSquaredTo(Player.GlobalPosition) > 35 * 35) continue;
                t.Sleeping = false;
                var lift = Vector3.Up * (wind.Length() * 0.35f);
                t.ApplyCentralForce((wind + lift) * t.Info.WindFactor * t.Mass);
            }
            return;
        }

        _untilGust -= delta;
        if (_untilGust > 0) return;
        _untilGust = _rng.RandfRange(8f, 18f);
        _gustLength = _gustLeft = _rng.RandfRange(1.5f, 3.5f);
        float a = _rng.RandfRange(0, Mathf.Tau);
        _dir = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
        _strength = _rng.RandfRange(5f, 11f);
    }
}
