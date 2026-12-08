using System;
using Godot;

namespace CozyTrash;

/// <summary>
/// Grab / hold / throw / bag logic plus all the viewmodel juice for the tongs.
/// Lives under the player camera.
/// </summary>
public partial class Grabber : Node3D
{
    public PlayerController Player { get; set; }
    public BagView Bag { get; set; }

    public TrashItem Held { get; private set; }
    public TrashItem Hover { get; private set; }
    public bool HoldingSnug => Held != null && !Held.IsPulling;
    public Tongs Tongs => _tongs;

    public event Action<TrashItem> Grabbed;     // item reached the jaws
    public event Action<TrashItem> Bagged;
    public event Action BagFullAttempt;
    public event Action<TrashItem> Thrown;

    static readonly Vector3 RestPos = new(0.24f, -0.27f, -0.1f);
    static readonly Vector3 RestRot = new(4f, 10f, 0f);

    Camera3D _cam;
    Node3D _rig;
    Tongs _tongs;
    ShapeCast3D _cast;
    Vector3 _prevTip;
    double _holdTime;

    // viewmodel springs
    float _punch, _punchVel;
    Vector2 _sway, _swayVel;
    float _bobT;
    Vector3 _tug;

    public override void _Ready()
    {
        _cam = GetParent<Camera3D>();
        _rig = new Node3D { Name = "Rig", Position = RestPos, RotationDegrees = RestRot };
        AddChild(_rig);
        _tongs = new Tongs { Name = "Tongs" };
        _rig.AddChild(_tongs);

        _cast = new ShapeCast3D
        {
            Name = "AimCast",
            Shape = new SphereShape3D { Radius = 0.14f },
            CollisionMask = Layers.Trash,
            Enabled = false,
            MaxResults = 4,
        };
        _cam.AddChild(_cast);
    }

    float Reach => GameState.Instance.Value(UpgradeId.Reach);
    float PullSpeed => GameState.Instance.Value(UpgradeId.Grip);

    // ------------------------------------------------------------------ physics / input

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        var tip = _tongs.Tip.GlobalPosition;
        var tipVel = ((tip - _prevTip) / Mathf.Max(dt, 0.0001f)).LimitLength(25f);
        _prevTip = tip;

        if (Held != null && !IsInstanceValid(Held)) Held = null;
        bool inputOn = Player != null && Player.InputEnabled && Input.MouseMode == Input.MouseModeEnum.Captured;

        if (Held == null)
        {
            UpdateHover(inputOn);
            if (inputOn && Input.IsActionJustPressed(GameInput.Grab))
            {
                if (Hover != null) StartGrab(Hover);
                else EmptySnap();
            }
            if (Held == null && !Input.IsActionPressed(GameInput.Grab))
                _tongs.JawTarget = Tongs.OpenAngle;
            return;
        }

        // Holding something.
        Held.SetAnchorVelocity(tipVel);
        _holdTime += delta;

        if (!inputOn) return;

        bool toggle = GameState.Instance.ToggleGrab;
        if (toggle ? Input.IsActionJustPressed(GameInput.Grab) && _holdTime > 0.1 : !Input.IsActionPressed(GameInput.Grab))
        {
            Release(slipped: false);
            return;
        }

        if (Held.IsPulling && _holdTime > 1.2) { Release(slipped: true); return; }
        if (!Held.IsPulling && Held.GripError > 0.9f) { Release(slipped: true); return; }

        if (Input.IsActionJustPressed(GameInput.Throw)) { Throw(); return; }
        if (Input.IsActionJustPressed(GameInput.Interact)) TryBagHeld();
    }

    void UpdateHover(bool inputOn)
    {
        TrashItem best = inputOn ? FindTarget() : null;
        if (best == Hover) return;
        if (Hover != null && IsInstanceValid(Hover)) Hover.SetHighlighted(false);
        Hover = best;
        Hover?.SetHighlighted(true);
    }

    TrashItem FindTarget()
    {
        var space = GetWorld3D().DirectSpaceState;
        var from = _cam.GlobalPosition;
        var fwd = -_cam.GlobalBasis.Z;
        float reach = Reach;

        // 1) precise ray: what you're looking right at
        var q = PhysicsRayQueryParameters3D.Create(from, from + fwd * reach, Layers.World | Layers.Trash);
        q.ExcludeParentAndPlayer(Player);
        var hit = space.IntersectRay(q);
        float wallDist = reach;
        if (hit.Count > 0)
        {
            if (hit["collider"].AsGodotObject() is TrashItem t && Grabbable(t)) return t;
            wallDist = from.DistanceTo(hit["position"].AsVector3());
        }

        // 2) forgiving sphere sweep (aim assist) up to the first wall
        _cast.GlobalPosition = from;
        _cast.TargetPosition = new Vector3(0, 0, -Mathf.Max(wallDist, 0.3f));
        _cast.ForceShapecastUpdate();
        TrashItem best = null;
        float bestScore = float.MaxValue;
        for (int i = 0; i < _cast.GetCollisionCount(); i++)
        {
            if (_cast.GetCollider(i) is not TrashItem t || !Grabbable(t)) continue;
            var to = t.GlobalPosition - from;
            float along = to.Dot(fwd);
            if (along <= 0 || along > reach) continue;
            float off = (to - fwd * along).Length();
            if (off < bestScore && LineOfSight(space, from, t)) { bestScore = off; best = t; }
        }
        return best;
    }

    static bool Grabbable(TrashItem t) => !t.IsCollecting && !t.IsHeld && !t.Claimed;

    bool LineOfSight(PhysicsDirectSpaceState3D space, Vector3 from, TrashItem t)
    {
        var q = PhysicsRayQueryParameters3D.Create(from, t.GlobalPosition, Layers.World);
        return space.IntersectRay(q).Count == 0;
    }

    // ------------------------------------------------------------------ actions

    void StartGrab(TrashItem t)
    {
        Hover?.SetHighlighted(false);
        Hover = null;
        Held = t;
        _holdTime = 0;
        t.Arrived += OnArrived;
        t.BeginHold(_tongs.Tip, PullSpeed);
        _tongs.JawTarget = Tongs.OpenAngle + 4f; // open wide in anticipation
        _punchVel -= 2.2f;
        Sfx.Play(Sound.Whoosh, -16f, 0.1f, 1.6f);
    }

    void OnArrived(TrashItem t)
    {
        t.Arrived -= OnArrived;
        if (t != Held) return;
        float closed = Mathf.RadToDeg(Mathf.Asin(Mathf.Clamp((t.Radius - 0.006f) / 0.1f, 0f, 0.4f)));
        _tongs.JawTarget = closed;
        _tongs.Impulse(-260f);
        _punchVel += 1.4f;
        t.Squish(0.28f);

        Sfx.Play(Sound.TongGrip, -4f);
        Sfx.Play(t.Info.Sound switch
        {
            ImpactSound.Metal => Sound.CanCrunch,
            ImpactSound.Rustle => Sound.Rustle,
            ImpactSound.Plastic => Sound.PlasticBonk,
            _ => Sound.SoftTok,
        }, -5f, 0.1f);
        Fx.Burst(GetTree().CurrentScene, _tongs.Tip.GlobalPosition, new Color(1f, 0.92f, 0.6f), 10, 1.2f, 0.8f);
        Player?.AddShake(0.12f);
        Grabbed?.Invoke(t);
    }

    void EmptySnap()
    {
        _tongs.JawTarget = -2f;
        _tongs.Impulse(-200f);
        Sfx.Play(Sound.TongClack, -6f, 0.1f);
    }

    void Release(bool slipped)
    {
        var t = Held;
        Held = null;
        if (t == null || !IsInstanceValid(t)) return;
        t.Arrived -= OnArrived;
        t.EndHold();
        _tongs.JawTarget = Tongs.OpenAngle;
        _tongs.Impulse(220f);
        if (slipped) Sfx.Play(Sound.TongClack, -10f, 0.1f, 0.8f);
    }

    void Throw()
    {
        var t = Held;
        Release(slipped: false);
        if (t == null) return;
        var fwd = -_cam.GlobalBasis.Z;
        var vel = fwd * 9f + Vector3.Up * 1.5f + (Player?.Velocity ?? Vector3.Zero) * 0.6f;
        t.LinearVelocity = vel;
        t.AngularVelocity = new Vector3(GD.Randf() * 10 - 5, GD.Randf() * 10 - 5, GD.Randf() * 10 - 5);
        _punchVel -= 3f;
        Sfx.Play(Sound.Whoosh, -6f, 0.1f);
        Thrown?.Invoke(t);
    }

    void TryBagHeld()
    {
        var t = Held;
        if (t == null || t.IsPulling) return;
        if (!GameState.Instance.TryBag(t.Kind))
        {
            Sfx.Play(Sound.Denied, -8f, 0f);
            _tongs.Impulse(300f);
            BagFullAttempt?.Invoke();
            return;
        }
        Held = null;
        _tongs.JawTarget = Tongs.OpenAngle;
        _tongs.Impulse(250f);
        var mouth = Bag?.Mouth;
        t.Collect(mouth, () =>
        {
            Sfx.Play(Sound.BagPop, -4f);
            if (mouth != null && IsInstanceValid(mouth))
                Fx.Burst(mouth, mouth.GlobalPosition, new Color(1f, 0.85f, 0.5f), 8, 0.8f, 0.6f, -1f, 0.35f);
        });
        Bagged?.Invoke(t);
    }

    // ------------------------------------------------------------------ viewmodel motion

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        if (Player == null) return;

        // punch spring (forward thrust on grab, recoil on throw)
        _punchVel += (-_punch * 220f - _punchVel * 14f) * dt;
        _punch += _punchVel * dt;

        // sway: rig lags behind mouse look
        var look = Player.ConsumeLookDelta();
        var swayTarget = new Vector2(-look.X, -look.Y) * 0.06f;
        swayTarget = swayTarget.LimitLength(6f);
        _swayVel += ((swayTarget - _sway) * 180f - _swayVel * 16f) * dt;
        _sway += _swayVel * dt;

        // walk bob
        var hv = new Vector2(Player.Velocity.X, Player.Velocity.Z).Length();
        float moving = Player.IsOnFloor() ? Mathf.Clamp(hv / 5f, 0f, 1.3f) : 0f;
        _bobT += dt * (4f + hv * 1.6f);
        var bob = new Vector3(Mathf.Sin(_bobT) * 0.012f, -Mathf.Abs(Mathf.Cos(_bobT)) * 0.014f, 0) * moving;

        // tug: rig leans toward a dangling item, so you feel its weight
        var tugTarget = Vector3.Zero;
        if (HoldingSnug && IsInstanceValid(Held))
        {
            var local = _cam.GlobalBasis.Inverse() * (Held.GlobalPosition - _tongs.Tip.GlobalPosition);
            tugTarget = new Vector3(local.Y * 30f - Held.Mass * 12f, -local.X * 30f, 0).LimitLength(8f);
        }
        _tug = _tug.Lerp(tugTarget, 1f - Mathf.Exp(-dt * 10f));

        _rig.Position = RestPos + bob + new Vector3(0, 0, -_punch * 0.06f);
        _rig.RotationDegrees = RestRot + new Vector3(_sway.Y + _tug.X, _sway.X + _tug.Y, -_sway.X * 0.6f);
    }
}

static class RayQueryExt
{
    public static void ExcludeParentAndPlayer(this PhysicsRayQueryParameters3D q, PlayerController player)
    {
        if (player == null) return;
        q.Exclude = new Godot.Collections.Array<Rid> { player.GetRid() };
    }
}
