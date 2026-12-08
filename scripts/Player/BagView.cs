using Godot;

namespace CozyTrash;

/// <summary>
/// The trash bag hanging at the bottom-left of the screen. It swells as it fills,
/// bounces when something goes in, and changes colour with each bag upgrade.
/// Custom model: res://assets/props/trash_bag.tscn (root is scaled by fill level).
/// </summary>
public partial class BagView : Node3D
{
    const string CustomPath = "res://assets/props/trash_bag.tscn";
    static readonly Color[] TierColors =
    {
        new("4f7d5c"), new("4f6f9d"), new("d9822b"), new("8a5aa8"), new("c9463d"), new("e0b23a"),
    };

    /// <summary>Where collected trash flies to.</summary>
    public Node3D Mouth { get; private set; }

    Node3D _sack;
    MeshInstance3D _sackMesh;
    float _fill, _fillShown;
    float _bounce, _bounceVel;
    int _tier = -1;

    public override void _Ready()
    {
        _sack = new Node3D { Name = "Sack" };
        AddChild(_sack);
        if (ResourceLoader.Exists(CustomPath))
            _sack.AddChild(GD.Load<PackedScene>(CustomPath).Instantiate<Node3D>());
        else
            BuildPlaceholder();

        Mouth = new Node3D { Name = "Mouth", Position = new Vector3(0, 0.16f, 0) };
        AddChild(Mouth);

        var gs = GameState.Instance;
        gs.Changed += Refresh;
        gs.ItemBagged += _ => _bounceVel += 9f;
        gs.BagSold += (_, _, _) => _bounceVel -= 6f;
        Refresh();
        _fillShown = _fill;
    }

    public override void _ExitTree()
    {
        if (GameState.Instance != null) GameState.Instance.Changed -= Refresh;
    }

    void BuildPlaceholder()
    {
        var src = new SphereMesh { Radius = 0.12f, Height = 0.26f, RadialSegments = 12, Rings = 8 };
        var mesh = ProcMesh.Crumple(src, 11, 0.012f, 0.15f, Vector3.One,
            warp: q => new Vector3(q.X * (1f - Mathf.Max(0, q.Y) * 1.6f), q.Y, q.Z * (1f - Mathf.Max(0, q.Y) * 1.6f)));
        _sackMesh = ProcMesh.Instance(mesh, Toon.Mat(TierColors[0], shine: 0.35f), _sack, shadows: false);
        var tie = ProcMesh.Instance(new CylinderMesh { TopRadius = 0.035f, BottomRadius = 0.012f, Height = 0.07f, RadialSegments = 8, Rings = 1 },
            Toon.Mat(new Color("f2c14e")), _sack, new Vector3(0, 0.15f, 0), shadows: false);
        tie.RotationDegrees = new Vector3(0, 0, 10);
    }

    void Refresh()
    {
        var gs = GameState.Instance;
        if (gs == null) return;
        _fill = gs.BagFill;
        int tier = Mathf.Min(gs.Level(UpgradeId.Bag), TierColors.Length - 1);
        if (tier != _tier && _sackMesh != null)
        {
            _tier = tier;
            _sackMesh.MaterialOverride = Toon.Mat(TierColors[tier], shine: 0.35f);
        }
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        _fillShown = Mathf.Lerp(_fillShown, _fill, 1f - Mathf.Exp(-dt * 6f));
        const float k = 260f, c = 9f;
        _bounceVel += (-_bounce * k - _bounceVel * c) * dt;
        _bounce += _bounceVel * dt;

        float s = Mathf.Lerp(0.55f, 1.05f, _fillShown);
        _sack.Scale = new Vector3(s * (1 + _bounce * 0.08f), s * (1 - _bounce * 0.1f), s * (1 + _bounce * 0.08f));
        _sack.Position = new Vector3(0, -_bounce * 0.01f, 0);
    }
}
