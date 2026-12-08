using Godot;

namespace CozyTrash;

/// <summary>First-person walker. Builds its own collider, camera, grabber and bag view.</summary>
public partial class PlayerController : CharacterBody3D
{
    const float EyeHeight = 1.62f;
    const float Gravity = 18f;
    const float JumpVelocity = 5.6f;

    public Camera3D Camera { get; private set; }
    public Grabber Grabber { get; private set; }
    public BagView BagView { get; private set; }
    public bool InputEnabled { get; set; } = true;
    public Vector3 SpawnPoint { get; set; }

    Node3D _head;
    Area3D _feet;
    float _yaw, _pitch;
    Vector2 _lookDelta;
    float _shake;
    float _stepDist;
    float _bob;
    readonly FastNoiseLite _shakeNoise = new() { Frequency = 3f };

    public override void _Ready()
    {
        CollisionLayer = Layers.Player;
        CollisionMask = Layers.World;
        FloorMaxAngle = Mathf.DegToRad(50);
        FloorSnapLength = 0.3f;

        AddChild(new CollisionShape3D
        {
            Shape = new CapsuleShape3D { Radius = 0.4f, Height = 1.75f },
            Position = new Vector3(0, 0.875f, 0),
        });

        _head = new Node3D { Name = "Head", Position = new Vector3(0, EyeHeight, 0) };
        AddChild(_head);
        Camera = new Camera3D { Name = "Camera", Fov = 72f, Near = 0.03f, Far = 400f, Current = true };
        _head.AddChild(Camera);

        // Post-process ink outline quad (see shaders/outline_post.gdshader)
        var outline = new MeshInstance3D
        {
            Name = "InkOutline",
            Mesh = new QuadMesh { Size = new Vector2(2, 2) },
            ExtraCullMargin = 16384f,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/outline_post.gdshader") },
        };
        Camera.AddChild(outline);

        Grabber = new Grabber { Name = "Grabber", Player = this };
        Camera.AddChild(Grabber);

        BagView = new BagView { Name = "BagView", Position = new Vector3(-0.27f, -0.33f, -0.55f), RotationDegrees = new Vector3(8, 18, 0) };
        Camera.AddChild(BagView);
        Grabber.Bag = BagView;

        _feet = new Area3D
        {
            Name = "Feet",
            CollisionLayer = 0,
            CollisionMask = Layers.Trash,
            Monitorable = false,
        };
        _feet.AddChild(new CollisionShape3D { Shape = new SphereShape3D { Radius = 0.5f }, Position = new Vector3(0, 0.25f, 0) });
        AddChild(_feet);

        _yaw = Rotation.Y;
        SpawnPoint = GlobalPosition;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!InputEnabled || Input.MouseMode != Input.MouseModeEnum.Captured) return;
        if (e is InputEventMouseMotion m)
        {
            float sens = GameState.Instance?.MouseSensitivity ?? 0.0022f;
            _yaw -= m.Relative.X * sens;
            _pitch = Mathf.Clamp(_pitch - m.Relative.Y * sens, Mathf.DegToRad(-85), Mathf.DegToRad(85));
            _lookDelta += m.Relative;
            Rotation = new Vector3(0, _yaw, 0);
            _head.Rotation = new Vector3(_pitch, 0, 0);
        }
    }

    public Vector2 ConsumeLookDelta()
    {
        var d = _lookDelta;
        _lookDelta = Vector2.Zero;
        return d;
    }

    public void AddShake(float amount) => _shake = Mathf.Min(_shake + amount, 0.6f);

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        Rotation = new Vector3(0, _yaw, 0);
        _head.Rotation = new Vector3(_pitch, 0, 0);

        var v = Velocity;
        if (!IsOnFloor()) v.Y -= Gravity * dt;

        var input = Vector2.Zero;
        bool sprint = false;
        if (InputEnabled)
        {
            input = Input.GetVector(GameInput.Left, GameInput.Right, GameInput.Forward, GameInput.Back);
            sprint = Input.IsActionPressed(GameInput.Sprint);
            if (Input.IsActionJustPressed(GameInput.Jump) && IsOnFloor()) v.Y = JumpVelocity;
        }

        float speed = (GameState.Instance?.Value(UpgradeId.Shoes) ?? 4f) * (sprint ? 1.55f : 1f);
        var wish = (Transform.Basis * new Vector3(input.X, 0, input.Y)).Normalized() * speed;
        float accel = IsOnFloor() ? (input == Vector2.Zero ? 14f : 10f) : 3f;
        var hv = new Vector3(v.X, 0, v.Z).Lerp(wish, 1f - Mathf.Exp(-accel * dt));
        v.X = hv.X;
        v.Z = hv.Z;
        Velocity = v;
        MoveAndSlide();

        KickTrash(hv);
        Footsteps(hv.Length() * dt);

        if (GlobalPosition.Y < -15) { GlobalPosition = SpawnPoint; Velocity = Vector3.Zero; }
    }

    void KickTrash(Vector3 hv)
    {
        float speed = hv.Length();
        if (speed < 1.2f) return;
        var dir = hv / speed;
        foreach (var b in _feet.GetOverlappingBodies())
        {
            if (b is not TrashItem t || t == Grabber.Held) continue;
            var away = t.GlobalPosition - GlobalPosition;
            away.Y = 0;
            var push = (dir * 0.7f + away.Normalized() * 0.3f) * speed * 0.9f + Vector3.Up * speed * 0.35f;
            t.Kick(push);
        }
    }

    void Footsteps(float moved)
    {
        if (!IsOnFloor()) return;
        _stepDist += moved;
        if (_stepDist > 1.7f)
        {
            _stepDist = 0;
            Sfx.Play(Sound.Step, -20f, 0.15f);
        }
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        _shake = Mathf.Max(0, _shake - dt * 1.8f);
        float t = Time.GetTicksMsec() / 1000f;
        float s = _shake * _shake;
        Camera.Rotation = new Vector3(
            _shakeNoise.GetNoise2D(t * 60f, 0) * s * 0.06f,
            _shakeNoise.GetNoise2D(0, t * 60f) * s * 0.06f,
            _shakeNoise.GetNoise2D(t * 60f, 50f) * s * 0.04f);

        // gentle head bob
        var hv = new Vector2(Velocity.X, Velocity.Z).Length();
        if (IsOnFloor() && hv > 0.5f) _bob += dt * hv * 2.1f;
        float bobAmt = IsOnFloor() ? Mathf.Clamp(hv / 6f, 0f, 1f) : 0f;
        Camera.Position = new Vector3(Mathf.Sin(_bob) * 0.02f * bobAmt, Mathf.Abs(Mathf.Cos(_bob)) * 0.035f * bobAmt, 0);
    }
}
