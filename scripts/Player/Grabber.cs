using System;
using Godot;

namespace CozyTrash;

/// <summary>
/// Grab / hold / throw / bag logic plus all the viewmodel juice for the tongs.
/// Lives under the player camera.
///
/// A grab is a little three-beat move:
///   1. Reach: the tongs swing toward the trash and the shaft telescopes out to it,
///      jaws wide open (with a tiny wind-up first).
///   2. Chomp: the jaws snap shut on the trash where it lies, with a short pause,
///      a squish, sparkles and a sound for the material.
///   3. Reel in: the shaft retracts and the trash comes back dangling from the jaws.
/// </summary>
public partial class Grabber : Node3D
{
    enum State { Idle, Reaching, Holding, Returning }

    public PlayerController Player { get; set; }
    public BagView Bag { get; set; }

    public TrashItem Held { get; private set; }
    public TrashItem Hover { get; private set; }
    public bool HoldingSnug => Held != null;
    public bool IsReaching => _state == State.Reaching;
    public Tongs Tongs => _tongs;

    public event Action<TrashItem> Grabbed;     // jaws closed on an item
    public event Action<TrashItem> Bagged;
    public event Action BagFullAttempt;
    public event Action<TrashItem> Thrown;

    static readonly Vector3 RestPos = new(0.24f, -0.27f, -0.1f);
    static readonly Vector3 RestRot = new(4f, 10f, 0f);

    const float ChompPause = 0.09f;   // beat between jaws closing and reeling in
    const float MaxReachTime = 0.9f;

    Camera3D _cam;
    Node3D _rig;
    Tongs _tongs;
    ShapeCast3D _cast;
    Vector3 _prevTip;

    State _state = State.Idle;
    TrashItem _target;
    double _stateTime;
    float _chompTimer;
    bool _homeClicked = true;
    int _dormantPickTick;

    // reach springs (critically damped)
    float _ext, _extVel;
    float _aim, _aimVel;
    Vector3 _aimPoint = new(0, -0.3f, -2f); // in Grabber (camera) space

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

    /// <summary>Spring speed for the shaft. Comes from the "Snappy Spring" upgrade.</summary>
    float ReachOmega => 9f + GameState.Instance.Value(UpgradeId.Grip) * 0.9f;

    // ================================================================== physics / input

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        var tip = _tongs.Tip.GlobalPosition;
        var tipVel = ((tip - _prevTip) / Mathf.Max(dt, 0.0001f)).LimitLength(25f);
        _prevTip = tip;

        if (Held != null && !IsInstanceValid(Held)) { Held = null; SetState(State.Returning); }
        bool inputOn = Player != null && Player.InputEnabled && Input.MouseMode == Input.MouseModeEnum.Captured;
        bool toggle = GameState.Instance.ToggleGrab;

        switch (_state)
        {
            case State.Idle:
            case State.Returning:
                UpdateHover(inputOn);
                if (inputOn && Input.IsActionJustPressed(GameInput.Grab))
                {
                    if (Hover != null) StartReach(Hover);
                    else EmptySnap();
                }
                if (_state != State.Reaching && !Input.IsActionPressed(GameInput.Grab))
                    _tongs.JawTarget = Tongs.OpenAngle;
                break;

            case State.Reaching:
                if (!inputOn) break;
                bool letGo = toggle ? Input.IsActionJustPressed(GameInput.Grab) && _stateTime > 0.1 : !Input.IsActionPressed(GameInput.Grab);
                if (letGo) CancelReach(quiet: true);
                break;

            case State.Holding:
                Held.SetAnchorVelocity(tipVel);
                if (!inputOn) break;
                bool release = toggle ? Input.IsActionJustPressed(GameInput.Grab) && _stateTime > 0.15 : !Input.IsActionPressed(GameInput.Grab);
                if (release) { Release(slipped: false); break; }
                float slipLimit = _ext > 0.1f ? 1.6f : 0.9f;
                if (_chompTimer <= 0 && Held.GripError > slipLimit) { Release(slipped: true); break; }
                if (Input.IsActionJustPressed(GameInput.Throw)) { Throw(); break; }
                if (Input.IsActionJustPressed(GameInput.Interact)) TryBagHeld();
                break;
        }
    }

    void SetState(State s)
    {
        _state = s;
        _stateTime = 0;
    }

    void UpdateHover(bool inputOn)
    {
        TrashItem best = inputOn ? FindTarget() : null;

        // Inside a huge mound the piece you're aiming at may still be dormant (just a
        // MultiMesh instance). Every few ticks, ask the field to wake it up for us.
        if (best == null && inputOn && TrashField.Instance != null && ++_dormantPickTick % 4 == 0)
        {
            var from = _cam.GlobalPosition;
            var fwd = -_cam.GlobalBasis.Z;
            var t = TrashField.Instance.PromoteAlongRay(from, fwd, Reach);
            if (t != null && LineOfSight(GetWorld3D().DirectSpaceState, from, t)) best = t;
        }
        if (best == Hover) return;
        if (Hover != null && IsInstanceValid(Hover)) Hover.SetHighlighted(false);
        Hover = best;
        Hover?.SetHighlighted(true);
    }

    void ClearHover()
    {
        if (Hover != null && IsInstanceValid(Hover)) Hover.SetHighlighted(false);
        Hover = null;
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

    static bool LineOfSight(PhysicsDirectSpaceState3D space, Vector3 from, TrashItem t)
    {
        var q = PhysicsRayQueryParameters3D.Create(from, t.GlobalPosition, Layers.World);
        return space.IntersectRay(q).Count == 0;
    }

    // ================================================================== actions

    void StartReach(TrashItem t)
    {
        ClearHover();
        _target = t;
        SetState(State.Reaching);
        _homeClicked = false;
        _aimPoint = ToLocal(t.GripWorld);
        _tongs.JawTarget = Tongs.WideAngle;    // open wide in anticipation
        _tongs.Impulse(160f);
        _extVel -= 1.2f;                       // tiny wind-up before the lunge
        _punchVel += 1.2f;
        Sfx.Play(Sound.Whoosh, -11f, 0.08f, 1.5f);
    }

    void CancelReach(bool quiet)
    {
        _target = null;
        SetState(State.Returning);
        _tongs.JawTarget = -2f;
        _tongs.Impulse(-200f);
        if (!quiet) Sfx.Play(Sound.Denied, -14f, 0f);
        Sfx.Play(Sound.TongClack, -10f, 0.1f, 0.9f);
    }

    void Chomp(TrashItem t)
    {
        _target = null;
        Held = t;
        SetState(State.Holding);
        _chompTimer = ChompPause;
        t.BeginHold(_tongs.Tip);

        float closed = Mathf.RadToDeg(Mathf.Asin(Mathf.Clamp((t.Radius - 0.006f) / 0.1f, 0f, 0.4f)));
        _tongs.JawTarget = closed;
        _tongs.Impulse(-320f);
        _extVel = 0;
        t.Squish(0.3f);

        Sfx.Play(Sound.TongGrip, -3f);
        Sfx.Play(t.Info.Sound switch
        {
            ImpactSound.Metal => Sound.CanCrunch,
            ImpactSound.Glass => Sound.GlassClink,
            ImpactSound.Rustle => Sound.Rustle,
            ImpactSound.Plastic => Sound.PlasticBonk,
            _ => Sound.SoftTok,
        }, -4f, 0.1f);
        Fx.Burst(GetTree().CurrentScene, _tongs.Tip.GlobalPosition, new Color(1f, 0.92f, 0.6f), 12, 1.4f, 0.9f);
        Player?.AddShake(0.14f);
        Grabbed?.Invoke(t);
    }

    void EmptySnap()
    {
        _tongs.JawTarget = -2f;
        _tongs.Impulse(-200f);
        _extVel += 1.6f; // little poke forward
        Sfx.Play(Sound.TongClack, -6f, 0.1f);
    }

    void Release(bool slipped)
    {
        var t = Held;
        Held = null;
        SetState(State.Returning);
        _tongs.JawTarget = Tongs.OpenAngle;
        _tongs.Impulse(220f);
        if (t == null || !IsInstanceValid(t)) return;
        t.EndHold();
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
        if (t == null) return;
        if (!GameState.Instance.TryBag(t.Kind))
        {
            Sfx.Play(Sound.Denied, -8f, 0f);
            _tongs.Impulse(300f);
            BagFullAttempt?.Invoke();
            return;
        }
        Held = null;
        SetState(State.Returning);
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

    // ================================================================== reach + viewmodel motion

    /// <summary>Implicit critically-damped spring step (stable at any frame rate).</summary>
    static void Spring(ref float x, ref float v, float target, float omega, float dt)
    {
        float f = 1f + 2f * dt * omega;
        float oo = omega * omega;
        float hoo = dt * oo;
        float hhoo = dt * hoo;
        float detInv = 1f / (f + hhoo);
        float nx = (f * x + dt * v + hhoo * target) * detInv;
        float nv = (v + hoo * (target - x)) * detInv;
        x = nx;
        v = nv;
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        if (Player == null) return;
        _stateTime += delta;

        // ---- base pose: sway, bob, punch --------------------------------------
        _punchVel += (-_punch * 220f - _punchVel * 14f) * dt;
        _punch += _punchVel * dt;

        var look = Player.ConsumeLookDelta();
        var swayTarget = new Vector2(-look.X, -look.Y) * 0.06f;
        swayTarget = swayTarget.LimitLength(6f);
        _swayVel += ((swayTarget - _sway) * 180f - _swayVel * 16f) * dt;
        _sway += _swayVel * dt;

        var hv = new Vector2(Player.Velocity.X, Player.Velocity.Z).Length();
        float moving = Player.IsOnFloor() ? Mathf.Clamp(hv / 5f, 0f, 1.3f) : 0f;
        _bobT += dt * (4f + hv * 1.6f);
        var bob = new Vector3(Mathf.Sin(_bobT) * 0.012f, -Mathf.Abs(Mathf.Cos(_bobT)) * 0.014f, 0) * moving;

        var tugTarget = Vector3.Zero;
        if (Held != null && IsInstanceValid(Held) && _ext < 0.15f)
        {
            var local = _cam.GlobalBasis.Inverse() * (Held.GlobalPosition - _tongs.Tip.GlobalPosition);
            tugTarget = new Vector3(local.Y * 30f - Held.Mass * 12f, -local.X * 30f, 0).LimitLength(8f);
        }
        _tug = _tug.Lerp(tugTarget, 1f - Mathf.Exp(-dt * 10f));

        var rigPos = RestPos + bob + new Vector3(0, 0, -_punch * 0.06f);
        var restRot = RestRot + new Vector3(_sway.Y + _tug.X, _sway.X + _tug.Y, -_sway.X * 0.6f);
        var restQ = Basis.FromEuler(restRot * (Mathf.Pi / 180f)).GetRotationQuaternion();

        // ---- reach state machine ----------------------------------------------
        float extTarget = 0f, aimTarget = 0f, omega = ReachOmega;
        if (_state == State.Reaching)
        {
            if (_target == null || !IsInstanceValid(_target) || !Grabbable(_target)
                || _target.GlobalPosition.DistanceTo(_cam.GlobalPosition) > Reach + 0.75f
                || _stateTime > MaxReachTime)
            {
                CancelReach(quiet: false);
            }
            else
            {
                _aimPoint = ToLocal(_target.GripWorld);
                var d = _aimPoint - rigPos;
                extTarget = Mathf.Max(0f, d.Length() - _tongs.BaseReach);
                aimTarget = 1f;
            }
        }
        else if (_state == State.Holding)
        {
            if (_chompTimer > 0)
            {
                // hold still for a beat after the jaws close: the "chomp"
                _chompTimer -= dt;
                extTarget = _ext;
                aimTarget = _aim;
                _extVel = _aimVel = 0;
            }
            else omega = ReachOmega * 0.6f; // reel in a little slower, trash swinging
        }
        else omega = ReachOmega * 0.8f;

        Spring(ref _ext, ref _extVel, extTarget, omega, dt);
        Spring(ref _aim, ref _aimVel, aimTarget, omega * 1.2f, dt);
        _aim = Mathf.Clamp(_aim, 0f, 1f);

        var q = restQ;
        if (_aim > 0.001f)
        {
            var dir = _aimPoint - rigPos;
            if (dir.LengthSquared() > 0.0001f)
            {
                var aimQ = Basis.LookingAt(dir.Normalized(), Vector3.Up).GetRotationQuaternion();
                q = restQ.Slerp(aimQ, _aim);
            }
        }

        _rig.Position = rigPos;
        _rig.Quaternion = q;
        _tongs.Extension = _ext;

        // jaws reached the trash?
        if (_state == State.Reaching && _target != null && IsInstanceValid(_target))
        {
            float err = _tongs.Tip.GlobalPosition.DistanceTo(_target.GripWorld);
            if (err < 0.05f || (_stateTime > 0.45 && err < 0.15f))
                Chomp(_target);
        }

        // satisfying little click when the shaft is back home
        if (!_homeClicked && _state != State.Reaching && _ext < 0.03f && _aim < 0.1f)
        {
            _homeClicked = true;
            if (Held != null) Sfx.Play(Sound.TongClack, -15f, 0.1f, 1.35f);
        }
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
