using Godot;

namespace CozyTrash;

/// <summary>
/// The grabber viewmodel: handle, trigger, shaft and two spring-animated jaws.
/// Purely visual; Grabber drives it. Replace the placeholder by dropping a scene at
/// res://assets/props/tongs.tscn with Node3D children named "JawLeft", "JawRight",
/// "Trigger" and "Tip" (the jaws rotate around their local Y axis).
/// </summary>
public partial class Tongs : Node3D
{
    const string CustomPath = "res://assets/props/tongs.tscn";
    public const float OpenAngle = 24f;

    public Node3D Tip { get; private set; }
    Node3D _jawL, _jawR, _trigger;

    // Jaw spring state (degrees).
    float _jaw = OpenAngle, _jawVel;
    public float JawTarget { get; set; } = OpenAngle;
    public float JawAngle => _jaw;

    public override void _Ready()
    {
        if (ResourceLoader.Exists(CustomPath))
        {
            var inst = GD.Load<PackedScene>(CustomPath).Instantiate<Node3D>();
            AddChild(inst);
            _jawL = inst.GetNodeOrNull<Node3D>("JawLeft");
            _jawR = inst.GetNodeOrNull<Node3D>("JawRight");
            _trigger = inst.GetNodeOrNull<Node3D>("Trigger");
            Tip = inst.GetNodeOrNull<Node3D>("Tip");
        }
        if (Tip == null) BuildPlaceholder();

        // Viewmodel shouldn't cast giant shadows across the street.
        SetNoShadows(this);
    }

    static void SetNoShadows(Node n)
    {
        if (n is GeometryInstance3D g) g.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        foreach (var c in n.GetChildren()) SetNoShadows(c);
    }

    void BuildPlaceholder()
    {
        // Local space: tongs point down -Z, handle at origin.
        var handleMat = Toon.Mat(new Color("e8743b"));
        var shaftMat = Toon.Mat(new Color("c9ccd1"), shine: 0.8f);
        var jawMat = Toon.Mat(new Color("3f8f6e"));
        var darkMat = Toon.Mat(new Color("3a3340"));
        const float len = 0.78f;

        // Pistol-grip handle
        var grip = ProcMesh.Instance(ProcMesh.Faceted(new BoxMesh { Size = new Vector3(0.035f, 0.13f, 0.05f) }), handleMat, this, new Vector3(0, -0.06f, 0.03f));
        grip.RotationDegrees = new Vector3(-18, 0, 0);
        ProcMesh.Instance(ProcMesh.Faceted(new BoxMesh { Size = new Vector3(0.045f, 0.05f, 0.14f) }), handleMat, this, new Vector3(0, 0, -0.03f));

        _trigger = new Node3D { Position = new Vector3(0, -0.035f, -0.045f) };
        AddChild(_trigger);
        ProcMesh.Instance(ProcMesh.Faceted(new BoxMesh { Size = new Vector3(0.018f, 0.06f, 0.016f) }), darkMat, _trigger, new Vector3(0, -0.03f, 0));

        // Shaft
        var shaft = ProcMesh.Instance(new CylinderMesh { TopRadius = 0.011f, BottomRadius = 0.011f, Height = len, RadialSegments = 8, Rings = 1 },
            shaftMat, this, new Vector3(0, 0, -0.1f - len * 0.5f));
        shaft.RotationDegrees = new Vector3(90, 0, 0);

        // Jaw hinge at the end of the shaft
        var hinge = new Node3D { Name = "Hinge", Position = new Vector3(0, 0, -0.1f - len) };
        AddChild(hinge);
        ProcMesh.Instance(ProcMesh.Faceted(new BoxMesh { Size = new Vector3(0.04f, 0.025f, 0.03f) }), darkMat, hinge);

        _jawL = BuildJaw(hinge, -1, jawMat, shaftMat);
        _jawR = BuildJaw(hinge, 1, jawMat, shaftMat);

        Tip = new Node3D { Name = "Tip", Position = new Vector3(0, 0, -0.1f - len - 0.1f) };
        AddChild(Tip);
    }

    static Node3D BuildJaw(Node3D hinge, int side, Material jawMat, Material armMat)
    {
        var pivot = new Node3D { Position = new Vector3(side * 0.012f, 0, 0) };
        hinge.AddChild(pivot);
        ProcMesh.Instance(ProcMesh.Faceted(new BoxMesh { Size = new Vector3(0.008f, 0.018f, 0.11f) }), armMat, pivot, new Vector3(0, 0, -0.055f));
        // rubbery cup pad facing inward
        var pad = ProcMesh.Instance(ProcMesh.Faceted(new BoxMesh { Size = new Vector3(0.012f, 0.04f, 0.05f) }), jawMat, pivot, new Vector3(-side * 0.006f, 0, -0.1f));
        pad.RotationDegrees = new Vector3(0, side * 8, 0);
        return pivot;
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        // Under-damped spring: jaws overshoot slightly and settle, a satisfying "snap".
        const float k = 900f, c = 26f;
        float acc = (JawTarget - _jaw) * k - _jawVel * c;
        _jawVel += acc * dt;
        _jaw += _jawVel * dt;
        _jaw = Mathf.Clamp(_jaw, -3f, OpenAngle + 8f);

        if (_jawL != null) _jawL.RotationDegrees = new Vector3(0, _jaw, 0);
        if (_jawR != null) _jawR.RotationDegrees = new Vector3(0, -_jaw, 0);
        if (_trigger != null)
        {
            float squeeze = 1f - Mathf.Clamp(_jaw / OpenAngle, 0f, 1f);
            _trigger.Position = new Vector3(0, -0.035f, -0.045f + squeeze * 0.02f);
        }
    }

    /// <summary>Give the jaws a little extra kick (e.g. when slamming shut).</summary>
    public void Impulse(float degreesPerSecond) => _jawVel += degreesPerSecond;
}
