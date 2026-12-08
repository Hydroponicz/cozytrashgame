using System;
using System.Collections.Generic;
using Godot;

namespace CozyTrash;

/// <summary>
/// A physical piece of trash. While held, the tongs drive it with a spring acting at
/// the "pinch point" so it dangles, swings and bumps into things instead of being
/// glued to the camera. That spring is most of what makes grabbing feel good.
/// </summary>
public partial class TrashItem : RigidBody3D
{
    public TrashKind Kind { get; set; }
    public TrashInfo Info => TrashCatalog.Get(Kind);

    /// <summary>Holds the meshes; squash/stretch happens here, not on the body.</summary>
    public Node3D Visual { get; set; }

    /// <summary>Local point the tongs pinch (set by the factory, e.g. a can's rim).</summary>
    public Vector3 GripPoint { get; set; }

    /// <summary>Rough radius, used for jaw closing angle and aim assist.</summary>
    public float Radius { get; set; } = 0.05f;

    public bool IsHeld => _anchor != null;
    public bool IsPulling => _anchor != null && _pulling;
    public bool IsCollecting { get; private set; }

    /// <summary>Set the moment a bin catches it, before the (deferred) collect starts.</summary>
    public bool Claimed { get; set; }

    /// <summary>Fired once when a pulled item reaches the tong jaws.</summary>
    public event Action<TrashItem> Arrived;

    // Hold spring (per unit mass). Critically-ish damped, stable at 120 Hz.
    const float Stiffness = 700f;
    const float Damping = 38f;
    const float MaxAccel = 90f;

    Node3D _anchor;
    Vector3 _anchorVel;
    bool _pulling;
    float _pullSpeed;
    float _lastSpeed;
    double _impactCooldown;
    double _kickCooldown;
    float _savedAngularDamp;
    readonly List<GeometryInstance3D> _geoms = new();
    bool _highlighted;
    Node3D _collectTarget;
    float _collectT;
    Vector3 _collectFrom;
    Action _collectDone;

    public override void _Ready()
    {
        CollisionLayer = Layers.Trash;
        CollisionMask = Layers.World | Layers.Trash;
        ContactMonitor = true;
        MaxContactsReported = 4;
        ContinuousCd = true;
        CanSleep = true;
        BodyEntered += OnBodyEntered;
        CollectGeometry(Visual ?? (Node)this);
    }

    void CollectGeometry(Node n)
    {
        if (n is GeometryInstance3D g) _geoms.Add(g);
        foreach (var c in n.GetChildren()) CollectGeometry(c);
    }

    public override void _PhysicsProcess(double delta)
    {
        _lastSpeed = LinearVelocity.Length();
        _impactCooldown -= delta;
        _kickCooldown -= delta;
        if (GlobalPosition.Y < -20) QueueFree(); // fell out of the world
    }

    public override void _Process(double delta)
    {
        if (!IsCollecting) return;
        _collectT += (float)delta / 0.24f;
        float t = Mathf.Clamp(_collectT, 0, 1);
        float e = t * t * (3 - 2 * t);
        var target = _collectTarget != null && IsInstanceValid(_collectTarget) ? _collectTarget.GlobalPosition : _collectFrom;
        var arc = Vector3.Up * Mathf.Sin(t * Mathf.Pi) * 0.12f;
        GlobalPosition = _collectFrom.Lerp(target, e) + arc;
        if (Visual != null) Visual.Scale = Vector3.One * Mathf.Lerp(1f, 0.15f, e);
        if (t >= 1f)
        {
            IsCollecting = false;
            _collectDone?.Invoke();
            QueueFree();
        }
    }

    // ------------------------------------------------------------------ grabbing

    public void BeginHold(Node3D anchor, float pullSpeed)
    {
        _anchor = anchor;
        _pulling = true;
        _pullSpeed = pullSpeed;
        _anchorVel = Vector3.Zero;
        _savedAngularDamp = AngularDamp;
        AngularDamp = 3f;
        CanSleep = false;
        Sleeping = false;
        SetHighlighted(false);
    }

    public void SetAnchorVelocity(Vector3 v) => _anchorVel = v;

    public void EndHold()
    {
        if (_anchor == null) return;
        _anchor = null;
        _pulling = false;
        AngularDamp = _savedAngularDamp;
        CanSleep = true;
        Sleeping = false;
    }

    /// <summary>Distance between pinch point and tong tip (for break-away checks).</summary>
    public float GripError => _anchor == null ? 0 : (_anchor.GlobalPosition - GlobalTransform * GripPoint).Length();

    public override void _IntegrateForces(PhysicsDirectBodyState3D state)
    {
        if (_anchor == null || IsCollecting) return;

        var xf = state.Transform;
        var target = _anchor.GlobalPosition;
        var grip = xf * GripPoint;

        if (_pulling)
        {
            // Zip toward the jaws, tightening up as it gets close.
            var to = target - grip;
            float dist = to.Length();
            var desired = (dist > 0.0001f ? to / dist : Vector3.Zero) * Mathf.Min(_pullSpeed, dist * 14f) + _anchorVel;
            state.LinearVelocity = state.LinearVelocity.Lerp(desired, 0.3f);
            state.AngularVelocity *= 0.92f;
            if (dist < 0.07f)
            {
                _pulling = false;
                CallDeferred(MethodName.EmitArrived);
            }
            return;
        }

        // Spring-damper at the pinch point: gravity still acts on the centre of mass,
        // so the item hangs and swings naturally from the tongs.
        var r = grip - xf.Origin;
        var pointVel = state.LinearVelocity + state.AngularVelocity.Cross(r);
        var accel = (target - grip) * Stiffness - (pointVel - _anchorVel) * Damping;
        accel = accel.LimitLength(MaxAccel);
        state.ApplyForce(accel * Mass, r);
        if (state.AngularVelocity.Length() > 25f)
            state.AngularVelocity = state.AngularVelocity.Normalized() * 25f;
    }

    void EmitArrived() => Arrived?.Invoke(this);

    // ------------------------------------------------------------------ feedback

    public void SetHighlighted(bool on)
    {
        if (on == _highlighted) return;
        _highlighted = on;
        foreach (var g in _geoms)
            if (IsInstanceValid(g)) g.MaterialOverlay = on ? Toon.HoverGlow : null;
    }

    /// <summary>Quick squash-and-stretch on the visual, for that "got it!" moment.</summary>
    public void Squish(float amount = 0.25f)
    {
        if (Visual == null) return;
        Visual.Scale = new Vector3(1 + amount, 1 - amount, 1 + amount);
        var tw = CreateTween();
        tw.TweenProperty(Visual, "scale", Vector3.One, 0.45f)
            .SetTrans(Tween.TransitionType.Elastic).SetEase(Tween.EaseType.Out);
    }

    /// <summary>Fly into the bag, shrink, and free.</summary>
    public void Collect(Node3D bagTarget, Action onDone)
    {
        EndHold();
        SetHighlighted(false);
        IsCollecting = true;
        Freeze = true;
        FreezeMode = FreezeModeEnum.Kinematic;
        CollisionLayer = 0;
        CollisionMask = 0;
        _collectTarget = bagTarget;
        _collectFrom = GlobalPosition;
        _collectT = 0;
        _collectDone = onDone;
    }

    /// <summary>Nudged by the player's feet while walking.</summary>
    public void Kick(Vector3 impulse)
    {
        if (IsHeld || IsCollecting || _kickCooldown > 0) return;
        _kickCooldown = 0.3;
        Sleeping = false;
        ApplyImpulse(impulse * Mass, new Vector3(0, 0.02f, 0));
    }

    void OnBodyEntered(Node body)
    {
        if (_impactCooldown > 0 || IsCollecting) return;
        float speed = Mathf.Max(_lastSpeed, LinearVelocity.Length());
        if (speed < 0.8f) return;
        _impactCooldown = 0.12;
        float vol = Mathf.Clamp(Mathf.LinearToDb(Mathf.Clamp(speed / 6f, 0.08f, 1f)), -24f, 0f);
        Sfx.PlayAt(Sfx.ImpactFor(Info.Sound), GlobalPosition, vol - 2f, 0.12f);
    }
}
