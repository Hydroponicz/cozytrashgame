using Godot;

namespace CozyTrash;

/// <summary>
/// Entry point (scenes/Main.tscn). Assembles the whole playable level in code so the
/// project runs with zero imported assets: lighting, city block, recycling center,
/// player, trash spawner, wind and HUD.
/// </summary>
public partial class Main : Node3D
{
    [Export] public ulong CitySeed { get; set; } = 20261208;

    public override void _Ready()
    {
        GameInput.Register();

        AddChild(new GameState { Name = "GameState" });
        AddChild(new Sfx { Name = "Sfx" });

        BuildLighting();

        var city = new CityBuilder(this, CitySeed);
        city.Build();

        var station = new RecyclingStation { Name = "RecyclingStation", Position = city.StationPosition, RotationDegrees = new Vector3(0, 135, 0) };
        AddChild(station);

        var player = new PlayerController { Name = "Player", Position = city.PlayerSpawn };
        AddChild(player);

        var trash = new TrashField { Name = "Trash", Areas = city.SpawnAreas, Player = player, Seed = CitySeed, Amount = GameState.Instance.TrashAmount };
        AddChild(trash);
        // pulling something out of a heap lets the rest of the heap tumble
        player.Grabber.Grabbed += t => trash.WakeAround(t.GlobalPosition, 0.7f);

        AddChild(new WindSystem { Name = "Wind", TrashRoot = trash.ActiveRoot, Player = player });
        AddChild(new Hud { Name = "Hud", Player = player, Station = station, Field = trash });

        AddFallingLeaves(player);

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
            LightColor = new Color("ffd2a1"),
            LightEnergy = 1.2f,
            ShadowEnabled = true,
            ShadowBlur = 1.5f,
            DirectionalShadowMaxDistance = 60f,
            RotationDegrees = new Vector3(-32, 40, 0),
        };
        AddChild(sun);

        var sky = new ProceduralSkyMaterial
        {
            SkyTopColor = new Color("6f93c2"),
            SkyHorizonColor = new Color("f2b98e"),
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
            FogLightColor = new Color("f6c9a0"),
            FogDensity = 0.005f,
            FogSkyAffect = 0.15f,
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

    void AddFallingLeaves(Node3D player)
    {
        var leaves = new CpuParticles3D
        {
            Name = "Leaves",
            Amount = 50,
            Lifetime = 9f,
            Preprocess = 9f,
            LocalCoords = false,
            Mesh = new QuadMesh
            {
                Size = new Vector2(0.09f, 0.06f),
                Material = new StandardMaterial3D
                {
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles,
                    VertexColorUseAsAlbedo = true,
                },
            },
            EmissionShape = CpuParticles3D.EmissionShapeEnum.Box,
            EmissionBoxExtents = new Vector3(18, 2, 18),
            Position = new Vector3(0, 9, 0),
            Direction = new Vector3(1, -0.2f, 0.3f),
            Spread = 40f,
            InitialVelocityMin = 0.2f,
            InitialVelocityMax = 0.8f,
            Gravity = new Vector3(0.25f, -0.55f, 0.1f),
            AngleMin = -180f,
            AngleMax = 180f,
            AngularVelocityMin = -120f,
            AngularVelocityMax = 120f,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        var ramp = new Gradient();
        ramp.SetColor(0, new Color("e8913a"));
        ramp.SetColor(1, new Color("c9542f"));
        leaves.ColorInitialRamp = ramp;
        player.AddChild(leaves);
    }
}
