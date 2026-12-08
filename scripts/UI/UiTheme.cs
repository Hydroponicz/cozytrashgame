using Godot;

namespace CozyTrash;

/// <summary>Warm, rounded "cozy" UI theme built in code (swap for a .tres theme later).</summary>
public static class UiTheme
{
    public static readonly Color Cream = new("fff4e0");
    public static readonly Color Ink = new("3d241c");
    public static readonly Color Brown = new("8a5a44");
    public static readonly Color Orange = new("e8743b");
    public static readonly Color Teal = new("3f8f7e");
    public static readonly Color Gold = new("f2c14e");

    public static Theme Create()
    {
        var th = new Theme { DefaultFontSize = 20 };

        var panel = Box(new Color(Cream, 0.96f), Brown, 18, 3);
        panel.ShadowColor = new Color(0.2f, 0.1f, 0.05f, 0.3f);
        panel.ShadowSize = 8;
        panel.SetContentMarginAll(18);
        th.SetStylebox("panel", "PanelContainer", panel);
        th.SetStylebox("panel", "Panel", panel);

        th.SetColor("font_color", "Label", Ink);

        th.SetStylebox("normal", "Button", Button(Orange));
        th.SetStylebox("hover", "Button", Button(Orange.Lightened(0.15f)));
        th.SetStylebox("pressed", "Button", Button(Orange.Darkened(0.15f)));
        th.SetStylebox("focus", "Button", new StyleBoxEmpty());
        th.SetStylebox("disabled", "Button", Button(new Color("c9b8a6")));
        th.SetColor("font_color", "Button", Cream);
        th.SetColor("font_hover_color", "Button", Colors.White);
        th.SetColor("font_pressed_color", "Button", Cream);
        th.SetColor("font_disabled_color", "Button", new Color("f2e8dc"));

        th.SetStylebox("background", "ProgressBar", Box(new Color("e6d3b3"), Brown, 10, 2));
        th.SetStylebox("fill", "ProgressBar", Box(Teal, Teal, 10, 0));

        th.SetColor("font_color", "CheckButton", Ink);
        th.SetColor("font_hover_color", "CheckButton", Ink);
        th.SetColor("font_pressed_color", "CheckButton", Ink);
        return th;
    }

    static StyleBoxFlat Box(Color bg, Color border, int radius, int borderWidth)
    {
        var sb = new StyleBoxFlat { BgColor = bg, BorderColor = border };
        sb.SetCornerRadiusAll(radius);
        sb.SetBorderWidthAll(borderWidth);
        return sb;
    }

    static StyleBoxFlat Button(Color c)
    {
        var sb = Box(c, c.Darkened(0.3f), 12, 2);
        sb.BorderWidthBottom = 5;
        sb.SetContentMarginAll(10);
        sb.ContentMarginLeft = sb.ContentMarginRight = 18;
        return sb;
    }

    public static LabelSettings Outlined(int size, Color? color = null)
        => new()
        {
            FontSize = size,
            FontColor = color ?? Cream,
            OutlineSize = Mathf.Max(4, size / 4),
            OutlineColor = Ink,
            ShadowColor = new Color(0, 0, 0, 0.25f),
            ShadowOffset = new Vector2(0, 2),
        };
}
