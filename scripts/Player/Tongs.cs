using Godot;

namespace CozyTrash;

/// <summary>
/// The grabber viewmodel: pistol-grip handle, trigger, a telescoping shaft and two
/// spring-animated jaws. Purely visual; Grabber drives it.
///
/// Custom model: res://assets/props/tongs.tscn. Tongs point down -Z from the handle at
/// the origin. Children used (all Node3D): "Head" (moved out along -Z when the shaft
/// extends; put the jaws and tip inside it), "JawLeft" / "JawRight" (rotate around
/// local Y), "Trigger" and "Tip" (where trash is held). Optional "Telescope": its
/// local Z scale is set to the extension in metres (model it 1 m long along -Z).
/// </summary>
public partial class Tongs : Node3D
{
    const string CustomPath = "res://assets/props/tongs.tscn";
    public const float OpenAngle = 24f;
    public const float WideAngle = 34f;

    const float ShaftStart = -0.1f;
    const float ShaftLen = 0.78f;

    public Node3D Tip { get; private set; }

    /// <summary>Extra shaft length in metres (0 = collapsed).</summary>
    public float Extension { get; set; }

    /// <summary>Distance from the handle (origin) to the tip when collapsed.</summary>
    public float BaseReach { get; private set; } = 0.98f;

    Node3D _head, _jawL, _jawR, _trigger, _telescope;
    MeshInstance3D _tube1, _tube2, _collar1, _collar2;
    float _headBaseZ;

    float _jaw = OpenAngle, _jawVel;
    public float JawTarget { get; set; } = OpenAngle;
    public float JawAngle => _jaw;

    public override void _Ready()
    {
        if (ResourceLoader.Exists(CustomPath))
        {
            var inst = GD.Load<PackedScene>(CustomPath).Instantiate<Node3D>();
            AddChild(inst);
            _head = inst.FindChild("Head") as Node3D;
            _jawL = inst.FindChild("JawLeft") as Node3D;
            _jawR = inst.FindChild("JawRight") as Node3D;
            _trigger = inst.FindChild("Trigger") as Node3D;
            _telescope = inst.FindChild("Telescope") as Node3D;
            Tip = inst.FindChild("Tip") as Node3D;
        }
        if (Tip == null) BuildPlaceholder();

        if (_head != null) _headBaseZ = _head.Position.Z;
        BaseReach = Mathf.Abs(ToLocal(Tip.GlobalPosition).Z);
        SetNoShadows(this);
    }

    static void SetNoShadows(Node n)
    {
        if (n is GeometryInstance3D g) g.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        foreach (var c in n.GetChildren()) SetNoShadows(c);
    }

    void BuildPlaceholder()
    {
        var handleMat = Toon.Mat(new Color("e8743b"));
        var shaftMat = Toon.Mat(new Color("c9ccd1"), shine: 0.8f);
        var innerMat = Toon.Mat(new Color("aeb3b9"), shine: 0.9f);
        var jawMat = Toon.Mat(new Color("3f8f6e"));
        var darkMat = Toon.Mat(new Color("3a3340"));

        var grip = ProcMesh.Instance(ProcMesh.Faceted(new BoxMesh { Size = new Vector3(0.035f, 0.13f, 0.05f) }), handleMat, this, new Vector3(0, -0.06f, 0.03f));
        grip.RotationDegrees = new Vector3(-18, 0, 0);
        ProcMesh.Instance(ProcMesh.Faceted(new BoxMesh { Size = new Vector3(0.045f, 0.05f, 0.14f) }), handleMat, this, new Vector3(0, 0, -0.03f));

        _trigger = new Node3D { Position = new Vector3(0, -0.035f, -0.045f) };
        AddChild(_trigger);
        ProcMesh.Instance(ProcMesh.Faceted(new BoxMesh { Size = new Vector3(0.018f, 0.06f, 0.016f) }), darkMat, _trigger, new Vector3(0, -0.03f, 0));

        // outer shaft (fixed)
        var shaft = ProcMesh.Instance(new CylinderMesh { TopRadius = 0.012f, BottomRadius = 0.012f, Height = ShaftLen, RadialSegments = 8, Rings = 1 },
            shaftMat, this, new Vector3(0, 0, ShaftStart - ShaftLen * 0.5f));
        shaft.RotationDegrees = new Vector3(90, 0, 0);

        // telescoping inner tubes (1 m tall meshes, scaled to the current extension)
        _tube1 = Tube(0.0095f, innerMat);
        _tube2 = Tube(0.0075f, innerMat);
        _collar1 = Collar(0.015f, darkMat);
        _collar1.Position = new Vector3(0, 0, ShaftStart - ShaftLen);
        _collar2 = Collar(0.012f, darkMat);

        _head = new Node3D { Name = "Head", Position = new Vector3(0, 0, ShaftStart - ShaftLen) };
        AddChild(_head);
        ProcMesh.Instance(ProcMesh.Faceted(new BoxMesh { Size = new Vector3(0.04f, 0.025f, 0.03f) }), darkMat, _head);
        _jawL = BuildJaw(_head, -1, jawMat, shaftMat);
        _jawR = BuildJaw(_head, 1, jawMat, shaftMat);
        Tip = new Node3D { Name = "Tip", Position = new Vector3(0, 0, -0.1f) };
        _head.AddChild(Tip);
    }

    MeshInstance3D Tube(float r, Material m)
    {
        var t = ProcMesh.Instance(new CylinderMesh { TopRadius = r, BottomRadius = r, Height = 1f, RadialSegments = 8, Rings = 1 }, m, this);
        t.Visible = false;
        return t;
    }

    MeshInstance3D Collar(float r, Material m)
    {
        var c = ProcMesh.Instance(new CylinderMesh { TopRadius = r, BottomRadius = r, Height = 0.025f, RadialSegments = 8, Rings = 1 }, m, this);
        c.RotationDegrees = new Vector3(90, 0, 0);
        return c;
    }

    static Node3D BuildJaw(Node3D hinge, int side, Material jawMat, Material armMat)
    {
        var pivot = new Node3D { Position = new Vector3(side * 0.012f, 0, 0) };
        hinge.AddChild(pivot);
        ProcMesh.Instance(ProcMesh.Faceted(new BoxMesh { Size = new Vector3(0.008f, 0.018f, 0.11f) }), armMat, pivot, new Vector3(0, 0, -0.055f));
        var pad = ProcMesh.Instance(ProcMesh.Faceted(new BoxMesh { Size = new Vector3(0.012f, 0.04f, 0.05f) }), jawMat, pivot, new Vector3(-side * 0.006f, 0, -0.1f));
        pad.RotationDegrees = new Vector3(0, side * 8, 0);
        return pivot;
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        // Under-damped spring: jaws overshoot slightly and settle, a satisfying "snap".
        const float k = 900f, c = 26f;
        _jawVel += ((JawTarget - _jaw) * k - _jawVel * c) * dt;
        _jaw = Mathf.Clamp(_jaw + _jawVel * dt, -3f, WideAngle + 8f);

        if (_jawL != null) _jawL.RotationDegrees = new Vector3(0, _jaw, 0);
        if (_jawR != null) _jawR.RotationDegrees = new Vector3(0, -_jaw, 0);
        if (_trigger != null)
        {
            float squeeze = 1f - Mathf.Clamp(_jaw / OpenAngle, 0f, 1f);
            _trigger.Position = new Vector3(0, -0.035f, -0.045f + squeeze * 0.02f);
        }

        float ext = Mathf.Max(0f, Extension);
        if (_head != null)
            _head.Position = new Vector3(_head.Position.X, _head.Position.Y, _headBaseZ - Extension);
        if (_telescope != null)
            _telescope.Scale = new Vector3(1, 1, Mathf.Max(ext, 0.001f));
        if (_tube1 != null)
        {
            // two nested tubes share the extension, each sliding out of the one before
            float baseZ = ShaftStart - ShaftLen;
            float half = ext * 0.5f;
            bool show = ext > 0.01f;
            _tube1.Visible = _tube2.Visible = _collar2.Visible = show;
            if (show)
            {
                SetTube(_tube1, baseZ + 0.02f, baseZ - half);
                SetTube(_tube2, baseZ - half + 0.02f, baseZ - ext);
                _collar2.Position = new Vector3(0, 0, baseZ - half);
            }
        }
    }

    static void SetTube(MeshInstance3D t, float zFrom, float zTo)
    {
        float len = Mathf.Max(zFrom - zTo, 0.001f);
        t.Position = new Vector3(0, 0, (zFrom + zTo) * 0.5f);
        t.Basis = new Basis(Vector3.Right, Mathf.Pi * 0.5f) * Basis.FromScale(new Vector3(1, len, 1));
    }

    /// <summary>Give the jaws a little extra kick (e.g. when slamming shut).</summary>
    public void Impulse(float degreesPerSecond) => _jawVel += degreesPerSecond;
}
