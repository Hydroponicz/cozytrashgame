using Godot;

namespace CozyTrash;

/// <summary>
/// Entry point (scenes/Main.tscn). Assembles the whole playable level in code so the
/// project runs with zero imported assets: lighting, the landfill mountain, recycling
/// stands, player, trash spawner, wind and HUD.
/// </summary>
public partial class Main : Node3D
{
    [Export] public ulong WorldSeed { get; set; } = 20261208;

    public override void _Ready()
    {
        GameInput.Register();

        AddChild(new GameState { Name = "GameState" });
        AddChild(new Sfx { Name = "Sfx" });

        BuildLighting();

        var landfill = new Landfill(this, WorldSeed);
        landfill.Build();

        // one stand at the foot of the mountain, one at the summit
        var baseStation = new RecyclingStation { Name = "RecyclingStation", Transform = landfill.BaseStation };
        var summitStation = new RecyclingStation { Name = "SummitStation", Transform = landfill.SummitStation };
        AddChild(baseStation);
        AddChild(summitStation);

        var player = new PlayerController { Name = "Player", Position = landfill.PlayerSpawn };
        AddChild(player);

        var trash = new TrashField
        {
            Name = "Trash",
            SurfacePoint = landfill.SurfacePoint,
            DumpSite = landfill.DumpSite,
            Player = player,
            Seed = WorldSeed,
            Amount = GameState.Instance.TrashAmount,
        };
        AddChild(trash);
        // pulling something out of a heap lets the rest of the heap tumble
        player.Grabber.Grabbed += t => trash.WakeAround(t.GlobalPosition, 0.7f);

        AddChild(new WindSystem { Name = "Wind", TrashRoot = trash.ActiveRoot, Player = player });
        AddChild(new Hud { Name = "Hud", Player = player, Stations = { baseStation, summitStation }, Field = trash });

        AddDriftingLitter(player);

        Input.MouseMode = Input.MouseModeEnum.Captured;
    }

    public override void _Notification(int what)
    {
        if (what == NotificationWMCloseRequest) GameState.Instance?.Save();
    }

    void BuildLighting()
    {
        // Golden-hour sun: low, warm, long soft shadows.
        var sun = new DirectionalLight3D
        {
            Name = "Sun",
            LightColor = new Color("ffcf9a"),
            LightEnergy = 1.15f,
            ShadowEnabled = true,
            ShadowBlur = 1.5f,
            DirectionalShadowMaxDistance = 100f,
            RotationDegrees = new Vector3(-32, 40, 0),
        };
        AddChild(sun);

        var sky = new ProceduralSkyMaterial
        {
            SkyTopColor = new Color("7f97b8"),
            SkyHorizonColor = new Color("e9bf98"),
            SkyCurve = 0.12f,
            GroundBottomColor = new Color("5a4640"),
            GroundHorizonColor = new Color("f2b98c"),
            SunAngleMax = 40f,
            SunCurve = 0.1f,
        };

        var env = new Environment
        {
            BackgroundMode = Environment.BGMode.Sky,
            Sky = new Sky { SkyMaterial = sky },
            AmbientLightSource = Environment.AmbientSource.Color,
            AmbientLightColor = new Color("b08fa0"), // warm lilac shadows
            AmbientLightEnergy = 0.55f,
            ReflectedLightSource = Environment.ReflectionSource.Disabled,
            TonemapMode = Environment.ToneMapper.Filmic,
            TonemapExposure = GraphicsSettings.BaseExposure,
            GlowEnabled = true,
            GlowIntensity = 0.45f,
            GlowBloom = 0.05f,
            GlowHdrThreshold = 1.3f,
            SsaoEnabled = true,
            SsaoRadius = 1.2f,
            SsaoIntensity = 1.4f,
            FogEnabled = true,
            // dusty landfill haze: the far side of the mountain and the city fade out
            FogLightColor = new Color("e6c4a2"),
            FogDensity = 0.0042f,
            FogSkyAffect = 0.25f,
            FogHeight = 30f,
            FogHeightDensity = 0.012f,
            AdjustmentEnabled = true,
            AdjustmentSaturation = 1.12f,
            AdjustmentContrast = 1.06f,
        };
        AddChild(new WorldEnvironment { Name = "WorldEnvironment", Environment = env });

        var gs = GameState.Instance;
        GraphicsSettings.Environment = env;
        GraphicsSettings.ApplyBrightness(gs.Brightness);
        GraphicsSettings.Apply(GetViewport(), gs.AntiAliasing, gs.Upscaling);
    }

    void AddDriftingLitter(Node3D player)
    {
        // dust motes and scraps of paper blowing across the dump
        var flecks = new CpuParticles3D
        {
            Name = "Litter",
            Amount = 70,
            Lifetime = 8f,
            Preprocess = 8f,
            LocalCoords = false,
            Mesh = new QuadMesh
            {
                Size = new Vector2(0.07f, 0.05f),
                Material = new StandardMaterial3D
                {
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles,
                    VertexColorUseAsAlbedo = true,
                },
            },
            EmissionShape = CpuParticles3D.EmissionShapeEnum.Box,
            EmissionBoxExtents = new Vector3(20, 4, 20),
            Position = new Vector3(0, 4, 0),
            Direction = new Vector3(1, 0.1f, 0.35f),
            Spread = 25f,
            InitialVelocityMin = 1.2f,
            InitialVelocityMax = 2.6f,
            Gravity = new Vector3(0.4f, -0.12f, 0.15f),
            AngleMin = -180f,
            AngleMax = 180f,
            AngularVelocityMin = -200f,
            AngularVelocityMax = 200f,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        var ramp = new Gradient();
        ramp.SetColor(0, new Color("f4ecdc"));
        ramp.SetColor(1, new Color("b59a7c"));
        flecks.ColorInitialRamp = ramp;
        player.AddChild(flecks);
    }
}
