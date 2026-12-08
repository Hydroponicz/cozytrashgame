using Godot;

namespace CozyTrash;

/// <summary>Little dot that blooms into a ring when the tongs can reach something.</summary>
public partial class Crosshair : Control
{
    public bool Targeting { get; set; }
    public bool Holding { get; set; }
    float _ring;
    float _pulse;

    public void Pulse() => _pulse = 1f;

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        float target = Holding ? 0.6f : (Targeting ? 1f : 0f);
        _ring = Mathf.Lerp(_ring, target, 1f - Mathf.Exp(-dt * 14f));
        _pulse = Mathf.Max(0, _pulse - dt * 3f);
        QueueRedraw();
    }

    public override void _Draw()
    {
        var c = Size * 0.5f;
        var ink = new Color(UiTheme.Ink, 0.8f);
        DrawCircle(c, 3.5f, ink);
        DrawCircle(c, 2.2f, UiTheme.Cream);
        if (_ring > 0.02f)
        {
            float r = 9f + _ring * 6f + _pulse * 10f;
            var col = Holding ? UiTheme.Teal : UiTheme.Gold;
            DrawArc(c, r, 0, Mathf.Tau, 32, new Color(UiTheme.Ink, 0.7f * _ring), 5f, true);
            DrawArc(c, r, 0, Mathf.Tau, 32, new Color(col, _ring), 2.5f, true);
        }
    }
}
