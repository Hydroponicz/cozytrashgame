using Godot;

namespace CozyTrash;

/// <summary>Small one-shot particle bursts (sparkles, dust puffs).</summary>
public static class Fx
{
    static QuadMesh _quad;
    static StandardMaterial3D _mat;

    static QuadMesh SparkMesh
    {
        get
        {
            if (_quad != null) return _quad;
            _mat = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles,
                VertexColorUseAsAlbedo = true,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            };
            _quad = new QuadMesh { Size = new Vector2(0.05f, 0.05f), Material = _mat };
            return _quad;
        }
    }

    public static void Burst(Node parent, Vector3 globalPos, Color color, int amount = 14,
        float speed = 1.6f, float size = 1f, float gravity = -2f, float life = 0.45f)
    {
        if (parent == null || !parent.IsInsideTree()) return;
        var p = new CpuParticles3D
        {
            OneShot = true,
            Amount = amount,
            Lifetime = life,
            Explosiveness = 1f,
            Mesh = SparkMesh,
            Direction = Vector3.Up,
            Spread = 180f,
            InitialVelocityMin = speed * 0.4f,
            InitialVelocityMax = speed,
            Gravity = new Vector3(0, gravity, 0),
            DampingMin = 2f,
            DampingMax = 4f,
            ScaleAmountMin = 0.6f * size,
            ScaleAmountMax = 1.4f * size,
            EmissionShape = CpuParticles3D.EmissionShapeEnum.Sphere,
            EmissionSphereRadius = 0.04f,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        var ramp = new Gradient();
        ramp.SetColor(0, color);
        ramp.SetColor(1, new Color(color, 0f));
        p.ColorRamp = ramp;
        parent.AddChild(p);
        p.GlobalPosition = globalPos;
        p.Emitting = true;
        p.GetTree().CreateTimer(life + 0.2f).Timeout += p.QueueFree;
    }
}
