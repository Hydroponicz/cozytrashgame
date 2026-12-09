using Godot;

namespace CozyTrash;

/// <summary>
/// The recycling centre kiosk. Walk up and press [E] to sell your bag and buy upgrades,
/// or toss trash straight into one of the three bins out front for instant coins.
/// Custom model: res://assets/props/recycling_station.tscn (front faces +Z; the bins'
/// catch areas and the interaction zone are still added by this script).
/// </summary>
public partial class RecyclingStation : Node3D
{
    const string CustomPath = "res://assets/props/recycling_station.tscn";

    public bool PlayerInRange { get; private set; }

    public override void _Ready()
    {
        if (ResourceLoader.Exists(CustomPath))
            AddChild(GD.Load<PackedScene>(CustomPath).Instantiate<Node3D>());
        else
            BuildPlaceholder();

        var zone = new Area3D { Name = "InteractZone", CollisionLayer = Layers.Interact, CollisionMask = Layers.Player, Monitorable = false };
        zone.AddChild(new CollisionShape3D { Shape = new SphereShape3D { Radius = 3.2f }, Position = new Vector3(0, 1, 1.4f) });
        AddChild(zone);
        zone.BodyEntered += b => { if (b is PlayerController) PlayerInRange = true; };
        zone.BodyExited += b => { if (b is PlayerController) PlayerInRange = false; };

        // three catch bins out front
        var colors = new[] { new Color("4f7fc4"), new Color("4f9d6a"), new Color("e8b33a") };
        var labels = new[] { "CANS", "PLASTIC", "CUPS" };
        for (int i = 0; i < 3; i++)
            AddBin(new Vector3(-1.25f + i * 1.25f, 0, 1.55f), colors[i], labels[i]);
    }

    void AddBin(Vector3 pos, Color color, string label)
    {
        var bin = new Node3D { Name = $"Bin{label}", Position = pos };
        AddChild(bin);

        if (!ResourceLoader.Exists(CustomPath))
        {
            var body = new CylinderMesh { TopRadius = 0.42f, BottomRadius = 0.34f, Height = 0.95f, RadialSegments = 12, Rings = 1, CapTop = false };
            var mi = ProcMesh.Instance(ProcMesh.Faceted(body), Toon.Mat(color), bin, new Vector3(0, 0.475f, 0));
            ProcMesh.Instance(new CylinderMesh { TopRadius = 0.38f, BottomRadius = 0.38f, Height = 0.02f, RadialSegments = 12, Rings = 1 },
                Toon.Mat(color.Darkened(0.55f)), bin, new Vector3(0, 0.78f, 0), shadows: false);
            ProcMesh.Instance(new TorusMesh { InnerRadius = 0.4f, OuterRadius = 0.46f, Rings = 12, RingSegments = 6 },
                Toon.Mat(color.Lightened(0.25f)), bin, new Vector3(0, 0.95f, 0));
            bin.AddChild(new Label3D
            {
                Text = label,
                FontSize = 40,
                OutlineSize = 10,
                PixelSize = 0.005f,
                Modulate = new Color("fff4e0"),
                OutlineModulate = Palette.Ink,
                Position = new Vector3(0, 0.5f, 0.42f),
                RotationDegrees = new Vector3(-6, 0, 0),
            });
        }

        // solid lower half, so things land "inside"
        var sb = new StaticBody3D { CollisionLayer = Layers.World, CollisionMask = 0 };
        sb.AddChild(new CollisionShape3D { Shape = new CylinderShape3D { Radius = 0.42f, Height = 0.6f }, Position = new Vector3(0, 0.3f, 0) });
        bin.AddChild(sb);

        var mouth = new Node3D { Name = "Mouth", Position = new Vector3(0, 0.6f, 0) };
        bin.AddChild(mouth);

        var catcher = new Area3D { Name = "Catcher", CollisionLayer = 0, CollisionMask = Layers.Trash, Monitorable = false };
        catcher.AddChild(new CollisionShape3D { Shape = new CylinderShape3D { Radius = 0.36f, Height = 0.6f }, Position = new Vector3(0, 0.9f, 0) });
        bin.AddChild(catcher);
        catcher.BodyEntered += b =>
        {
            if (b is not TrashItem t || t.IsHeld || t.IsCollecting || t.Claimed) return;
            t.Claimed = true;
            // physics state can't change inside a physics callback, so do it right after
            Callable.From(() =>
            {
                if (!IsInstanceValid(t)) return;
                var kind = t.Kind;
                t.Collect(mouth, null);
                GameState.Instance.SellDirect(kind);
                Sfx.PlayAt(Sound.Coins, mouth.GlobalPosition, -2f, 0.05f);
                Fx.Burst(this, mouth.GlobalPosition + Vector3.Up * 0.3f, new Color(1f, 0.85f, 0.35f), 18, 2.4f, 1.2f, -4f, 0.6f);
            }).CallDeferred();
        };
    }

    void BuildPlaceholder()
    {
        var teal = new Color("3f8f7e");
        var cream = new Color("f7e8cf");
        var orange = new Color("e8743b");
        var wood = Palette.Wood;

        void Box(Vector3 c, Vector3 s, Color col, bool collide = false, Vector3? rot = null)
        {
            var mi = ProcMesh.Instance(new BoxMesh { Size = s }, Toon.Mat(col), this, c);
            if (rot.HasValue) mi.RotationDegrees = rot.Value;
            if (!collide) return;
            var sb = new StaticBody3D { CollisionLayer = Layers.World, CollisionMask = 0, Position = c, RotationDegrees = rot ?? Vector3.Zero };
            sb.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = s } });
            AddChild(sb);
        }

        Box(new Vector3(0, 0.05f, 0), new Vector3(4.6f, 0.1f, 3.6f), new Color("cdb89c"), collide: true);
        Box(new Vector3(0, 1.4f, -0.9f), new Vector3(4.2f, 2.6f, 1.5f), teal, collide: true);
        Box(new Vector3(0, 0.6f, 0.05f), new Vector3(3.4f, 1.0f, 0.4f), wood, collide: true);
        Box(new Vector3(0, 1.12f, 0.08f), new Vector3(3.6f, 0.06f, 0.55f), cream);
        Box(new Vector3(0, 1.8f, -0.14f), new Vector3(3.2f, 1.0f, 0.04f), new Color("ffd9a0"));
        Box(new Vector3(0, 2.9f, -0.2f), new Vector3(4.8f, 0.14f, 2.8f), orange, rot: new Vector3(10, 0, 0));
        for (int i = 0; i < 6; i++)
            Box(new Vector3(-2.0f + i * 0.8f, 2.62f, 1.18f), new Vector3(0.4f, 0.3f, 0.05f), i % 2 == 0 ? cream : orange);
        foreach (var x in new[] { -2.1f, 2.1f })
            Box(new Vector3(x, 1.5f, 0.9f), new Vector3(0.12f, 2.8f, 0.12f), wood, collide: true);

        // crates and a plant for coziness
        Box(new Vector3(-1.9f, 0.4f, -0.05f), new Vector3(0.6f, 0.6f, 0.6f), wood.Lightened(0.15f), collide: true, rot: new Vector3(0, 12, 0));
        Box(new Vector3(-1.95f, 0.95f, -0.05f), new Vector3(0.45f, 0.45f, 0.45f), wood, rot: new Vector3(0, -8, 0));
        ProcMesh.Instance(new CylinderMesh { TopRadius = 0.25f, BottomRadius = 0.18f, Height = 0.4f, RadialSegments = 8, Rings = 1 },
            Toon.Mat(new Color("c96f5e")), this, new Vector3(1.95f, 0.3f, 0f));
        ProcMesh.Instance(ProcMesh.Crumple(new SphereMesh { Radius = 0.35f, Height = 0.6f, RadialSegments = 8, Rings = 5 }, 5, 0.06f, 0.02f, Vector3.One),
            Toon.Mat(Palette.Foliage[0], rim: 0.3f), this, new Vector3(1.95f, 0.75f, 0f));

        // price board on the booth
        AddChild(new Label3D
        {
            Text = "RECYCLING CENTER\nCans $6  Glass $5  Bottles $4  Boxes $3-4\nCups, Cartons & Wrappers $2  Paper & Bags $1",
            FontSize = 36,
            OutlineSize = 8,
            PixelSize = 0.0045f,
            Modulate = Palette.Ink,
            OutlineModulate = new Color("fff4e0"),
            Position = new Vector3(0, 2.0f, -0.1f),
        });

        // big sign you can see from across the park
        ProcMesh.Instance(new CylinderMesh { TopRadius = 0.06f, BottomRadius = 0.06f, Height = 2.2f, RadialSegments = 8, Rings = 1 },
            Toon.Mat(Palette.MetalGreen), this, new Vector3(1.6f, 4.0f, -1.1f));
        AddChild(new Label3D
        {
            Text = "RECYCLE",
            FontSize = 96,
            OutlineSize = 24,
            PixelSize = 0.012f,
            Modulate = new Color("fff4e0"),
            OutlineModulate = new Color("2f6b5e"),
            Billboard = BaseMaterial3D.BillboardModeEnum.FixedY,
            Position = new Vector3(0.4f, 5.2f, -1.1f),
        });
    }
}
