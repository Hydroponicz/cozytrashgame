using System.Collections.Generic;
using Godot;

namespace CozyTrash;

/// <summary>All 2D UI: crosshair + prompts, money, bag meter, toasts, shop and pause menu.</summary>
public partial class Hud : CanvasLayer
{
    public PlayerController Player { get; set; }
    public System.Collections.Generic.List<RecyclingStation> Stations { get; set; } = new();

    bool NearStation
    {
        get
        {
            foreach (var s in Stations) if (s != null && s.PlayerInRange) return true;
            return false;
        }
    }
    public TrashField Field { get; set; }

    GameState G => GameState.Instance;

    Control _root;
    Crosshair _cross;
    Label _targetLabel, _hintLabel, _promptLabel, _moneyLabel, _bagLabel, _bagValueLabel, _tidyLabel;
    ProgressBar _tidyBar;
    int _tidyMilestone = int.MinValue;
    ProgressBar _bagBar;
    PanelContainer _bagPanel;
    VBoxContainer _toasts;
    float _moneyShown;

    PanelContainer _shop;
    Label _shopBagInfo, _shopStats;
    Button _sellButton;
    readonly List<(UpgradeDef def, Label info, Button buy)> _upgradeRows = new();

    PanelContainer _pause;
    Button _resetButton;
    bool _resetArmed;

    bool _shopOpen, _paused;
    bool _toldBag, _toldSell;
    double _fullToastCooldown;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        Layer = 5;

        _root = new Control { MouseFilter = Control.MouseFilterEnum.Ignore, Theme = UiTheme.Create() };
        _root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(_root);

        BuildCenter();
        BuildMoney();
        BuildTidy();
        BuildBag();
        BuildToasts();
        BuildHelp();
        BuildShop();
        BuildPause();

        G.Changed += Refresh;
        G.ItemBagged += OnBagged;
        G.BagSold += OnSold;
        G.DirectSold += OnDirectSold;
        G.Upgraded += OnUpgraded;
        Player.Grabber.Grabbed += OnGrabbed;
        Player.Grabber.BagFullAttempt += OnBagFullAttempt;
        if (Field != null) Field.Changed += OnFieldChanged;

        _moneyShown = G.Money;
        Refresh();

        if (G.LifetimeItems == 0)
            Toast("Welcome to the block! Hold [Left Mouse] to grab trash with your tongs.", 6);
        else
        {
            _toldBag = _toldSell = true;
            Toast("Welcome back! The block missed you.", 3.5);
        }
    }

    public override void _ExitTree()
    {
        if (G == null) return;
        G.Changed -= Refresh;
        G.ItemBagged -= OnBagged;
        G.BagSold -= OnSold;
        G.DirectSold -= OnDirectSold;
        G.Upgraded -= OnUpgraded;
    }

    // ================================================================== layout helpers

    static T Place<T>(T c, Vector2 anchor, Vector2 offsetMin, Vector2 offsetMax) where T : Control
    {
        c.AnchorLeft = c.AnchorRight = anchor.X;
        c.AnchorTop = c.AnchorBottom = anchor.Y;
        c.OffsetLeft = offsetMin.X;
        c.OffsetTop = offsetMin.Y;
        c.OffsetRight = offsetMax.X;
        c.OffsetBottom = offsetMax.Y;
        return c;
    }

    static Label MakeLabel(string text, int size, Color? color = null, bool outlined = false)
    {
        var l = new Label { Text = text, MouseFilter = Control.MouseFilterEnum.Ignore };
        if (outlined) l.LabelSettings = UiTheme.Outlined(size, color);
        else
        {
            l.AddThemeFontSizeOverride("font_size", size);
            if (color.HasValue) l.AddThemeColorOverride("font_color", color.Value);
        }
        return l;
    }

    void BuildCenter()
    {
        _cross = Place(new Crosshair { MouseFilter = Control.MouseFilterEnum.Ignore }, new Vector2(0.5f, 0.5f), new Vector2(-40, -40), new Vector2(40, 40));
        _root.AddChild(_cross);

        _targetLabel = Place(MakeLabel("", 22, null, true), new Vector2(0.5f, 0.5f), new Vector2(-400, 34), new Vector2(400, 64));
        _targetLabel.HorizontalAlignment = HorizontalAlignment.Center;
        _root.AddChild(_targetLabel);

        _hintLabel = Place(MakeLabel("", 17, new Color("ffe6bf"), true), new Vector2(0.5f, 0.5f), new Vector2(-400, 64), new Vector2(400, 90));
        _hintLabel.HorizontalAlignment = HorizontalAlignment.Center;
        _root.AddChild(_hintLabel);

        _promptLabel = Place(MakeLabel("", 24, UiTheme.Gold, true), new Vector2(0.5f, 1f), new Vector2(-400, -190), new Vector2(400, -150));
        _promptLabel.HorizontalAlignment = HorizontalAlignment.Center;
        _root.AddChild(_promptLabel);
    }

    void BuildMoney()
    {
        var panel = Place(new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore }, new Vector2(1, 0), new Vector2(-230, 20), new Vector2(-20, 20));
        var hb = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        hb.AddThemeConstantOverride("separation", 10);
        panel.AddChild(hb);
        var coin = MakeLabel("$", 34, UiTheme.Gold, true);
        hb.AddChild(coin);
        _moneyLabel = MakeLabel("0", 32, UiTheme.Ink);
        _moneyLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _moneyLabel.HorizontalAlignment = HorizontalAlignment.Right;
        hb.AddChild(_moneyLabel);
        _root.AddChild(panel);
    }

    void BuildTidy()
    {
        var panel = Place(new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore }, new Vector2(1, 0), new Vector2(-300, 112), new Vector2(-20, 112));
        var vb = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        vb.AddThemeConstantOverride("separation", 4);
        panel.AddChild(vb);
        _tidyLabel = MakeLabel("Surveying the mess...", 17);
        vb.AddChild(_tidyLabel);
        _tidyBar = new ProgressBar { ShowPercentage = false, CustomMinimumSize = new Vector2(0, 14), MaxValue = 1, Step = 0.001, MouseFilter = Control.MouseFilterEnum.Ignore };
        vb.AddChild(_tidyBar);
        _root.AddChild(panel);
    }

    void OnFieldChanged()
    {
        if (Field == null || Field.TotalSpawned == 0) return;
        if (Field.IsGenerating)
        {
            _tidyLabel.Text = $"Garbage trucks arriving...  {Field.Remaining:N0}";
            _tidyBar.Value = 0;
            return;
        }
        float t = Field.Tidied;
        _tidyLabel.Text = $"Mountain cleared  {t * 100f:0.0}%   ({Field.Remaining:N0} left)";
        _tidyBar.Value = t;

        int[] marks = { 10, 25, 50, 75, 90, 100 };
        int reached = -1;
        for (int i = 0; i < marks.Length; i++) if (t * 100f >= marks[i]) reached = i;
        if (_tidyMilestone == int.MinValue) { _tidyMilestone = reached; return; } // no toast on first count
        if (reached > _tidyMilestone)
        {
            Toast(marks[reached] >= 100 ? "Every last scrap is gone. You moved a mountain!" :
                $"{marks[reached]}% of the mountain cleared. The kites are getting worried.", 4);
            Sfx.Play(Sound.Purchase, -8f, 0f);
        }
        _tidyMilestone = reached; // also drops back down when more trash gets dumped
    }

    void BuildBag()
    {
        _bagPanel = Place(new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore }, new Vector2(0, 1), new Vector2(20, -128), new Vector2(320, -20));
        var vb = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        vb.AddThemeConstantOverride("separation", 6);
        _bagPanel.AddChild(vb);
        _bagLabel = MakeLabel("BAG", 20);
        vb.AddChild(_bagLabel);
        _bagBar = new ProgressBar { ShowPercentage = false, CustomMinimumSize = new Vector2(0, 20), MouseFilter = Control.MouseFilterEnum.Ignore };
        vb.AddChild(_bagBar);
        _bagValueLabel = MakeLabel("", 16, UiTheme.Brown);
        vb.AddChild(_bagValueLabel);
        _root.AddChild(_bagPanel);
        _bagPanel.PivotOffset = new Vector2(150, 54);
    }

    void BuildToasts()
    {
        _toasts = Place(new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore }, new Vector2(0.5f, 0), new Vector2(-380, 24), new Vector2(380, 24));
        _toasts.AddThemeConstantOverride("separation", 8);
        _root.AddChild(_toasts);
    }

    void BuildHelp()
    {
        var help = Place(MakeLabel("WASD walk  ·  Shift hurry  ·  Hold LMB grab  ·  E bag / talk  ·  RMB toss  ·  Esc menu", 14, new Color("fff4e0d0"), true),
            new Vector2(1, 1), new Vector2(-760, -34), new Vector2(-20, -12));
        help.HorizontalAlignment = HorizontalAlignment.Right;
        _root.AddChild(help);
    }

    // ================================================================== shop

    void BuildShop()
    {
        _shop = Place(new PanelContainer { Visible = false }, new Vector2(0.5f, 0.5f), new Vector2(-340, -290), new Vector2(340, 290));
        _root.AddChild(_shop);
        var vb = new VBoxContainer();
        vb.AddThemeConstantOverride("separation", 12);
        _shop.AddChild(vb);

        vb.AddChild(MakeLabel("Recycling Center", 32, UiTheme.Teal));
        vb.AddChild(MakeLabel("Thanks for keeping the block tidy, neighbour!", 17, UiTheme.Brown));

        var sellRow = new HBoxContainer();
        sellRow.AddThemeConstantOverride("separation", 12);
        _shopBagInfo = MakeLabel("", 19);
        _shopBagInfo.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _shopBagInfo.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        sellRow.AddChild(_shopBagInfo);
        _sellButton = new Button { Text = "Sell bag", CustomMinimumSize = new Vector2(150, 0) };
        _sellButton.Pressed += () =>
        {
            if (G.SellBag() == 0) Sfx.Play(Sound.Denied, -8f, 0f);
        };
        sellRow.AddChild(_sellButton);
        vb.AddChild(sellRow);

        vb.AddChild(new HSeparator());
        vb.AddChild(MakeLabel("Upgrades", 24, UiTheme.Orange));

        foreach (var def in GameState.Upgrades)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 12);
            var info = MakeLabel("", 17);
            info.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            row.AddChild(info);
            var buy = new Button { CustomMinimumSize = new Vector2(150, 0) };
            var id = def.Id;
            buy.Pressed += () =>
            {
                if (!G.TryBuy(id)) Sfx.Play(Sound.Denied, -8f, 0f);
            };
            row.AddChild(buy);
            vb.AddChild(row);
            _upgradeRows.Add((def, info, buy));
        }

        vb.AddChild(new HSeparator());
        var footer = new HBoxContainer();
        _shopStats = MakeLabel("", 15, UiTheme.Brown);
        _shopStats.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        footer.AddChild(_shopStats);
        var close = new Button { Text = "Back to it  [E]" };
        close.Pressed += CloseShop;
        footer.AddChild(close);
        vb.AddChild(footer);
    }

    void OpenShop()
    {
        _shopOpen = true;
        _shop.Visible = true;
        Player.InputEnabled = false;
        Input.MouseMode = Input.MouseModeEnum.Visible;
        _shop.Scale = new Vector2(0.9f, 0.9f);
        _shop.PivotOffset = _shop.Size * 0.5f;
        CreateTween().TweenProperty(_shop, "scale", Vector2.One, 0.25f).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
        Sfx.Play(Sound.TongGrip, -10f, 0f, 1.4f);
        Refresh();
    }

    void CloseShop()
    {
        _shopOpen = false;
        _shop.Visible = false;
        Player.InputEnabled = true;
        Input.MouseMode = Input.MouseModeEnum.Captured;
    }

    // ================================================================== pause

    void BuildPause()
    {
        _pause = Place(new PanelContainer { Visible = false }, new Vector2(0.5f, 0.5f), new Vector2(-290, -385), new Vector2(290, 385));
        _root.AddChild(_pause);
        var vb = new VBoxContainer();
        vb.AddThemeConstantOverride("separation", 14);
        _pause.AddChild(vb);
        vb.AddChild(MakeLabel("Taking a breather", 30, UiTheme.Teal));

        var resume = new Button { Text = "Resume" };
        resume.Pressed += () => SetPaused(false);
        vb.AddChild(resume);

        var toggle = new CheckButton { Text = "Click to grab / click to let go", ButtonPressed = G.ToggleGrab };
        toggle.Toggled += on => { G.ToggleGrab = on; G.Save(); };
        vb.AddChild(toggle);

        vb.AddChild(MakeLabel("Mouse sensitivity", 17, UiTheme.Brown));
        var sens = new HSlider { MinValue = 0.0005, MaxValue = 0.006, Step = 0.0001, Value = G.MouseSensitivity };
        sens.ValueChanged += v => G.MouseSensitivity = (float)v;
        sens.DragEnded += _ => G.Save();
        vb.AddChild(sens);

        vb.AddChild(new HSeparator());
        vb.AddChild(MakeLabel("Brightness", 17, UiTheme.Brown));
        var bright = new HSlider { MinValue = 0.5, MaxValue = 1.5, Step = 0.01, Value = G.Brightness };
        bright.ValueChanged += v => { G.Brightness = (float)v; GraphicsSettings.ApplyBrightness(G.Brightness); };
        bright.DragEnded += _ => G.Save();
        vb.AddChild(bright);

        vb.AddChild(GraphicsRow("Anti-aliasing", GraphicsSettings.AaNames, (int)G.AntiAliasing, i => G.AntiAliasing = (AaMode)i));
        vb.AddChild(GraphicsRow("Upscaling", GraphicsSettings.UpscaleNames, (int)G.Upscaling, i => G.Upscaling = (UpscaleMode)i));
        vb.AddChild(new HSeparator());

        vb.AddChild(GraphicsRow("Trash amount", TrashField.AmountNames, (int)G.TrashAmount, i =>
        {
            // takes effect by rebuilding the block
            G.TrashAmount = (TrashAmount)i;
            G.Save();
            GetTree().Paused = false;
            Input.MouseMode = Input.MouseModeEnum.Captured;
            GetTree().CallDeferred(SceneTree.MethodName.ReloadCurrentScene);
        }));

        var dump = new Button { Text = "Call in another garbage truck" };
        dump.Pressed += () =>
        {
            int n = Field?.DumpTruckload(2) ?? 0;
            if (n > 0)
            {
                SetPaused(false);
                Toast($"CRASH! A garbage truck hit a pothole nearby. {n} more pieces to tidy.", 4);
                Player.AddShake(0.4f);
            }
        };
        vb.AddChild(dump);

        _resetButton = new Button { Text = "Reset progress" };
        _resetButton.Pressed += () =>
        {
            if (!_resetArmed) { _resetArmed = true; _resetButton.Text = "Really? Click again"; return; }
            _resetArmed = false;
            _resetButton.Text = "Reset progress";
            G.ResetProgress();
            Toast("Fresh start. Same lovely block.", 3);
        };
        vb.AddChild(_resetButton);

        var quit = new Button { Text = "Quit" };
        quit.Pressed += () => { G.Save(); GetTree().Quit(); };
        vb.AddChild(quit);
    }

    Control GraphicsRow(string title, string[] names, int selected, System.Action<int> set)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 10);
        var l = MakeLabel(title, 17, UiTheme.Brown);
        l.CustomMinimumSize = new Vector2(130, 0);
        row.AddChild(l);
        var opt = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        foreach (var n in names) opt.AddItem(n);
        opt.Selected = selected;
        opt.ItemSelected += i =>
        {
            set((int)i);
            GraphicsSettings.Apply(GetViewport(), G.AntiAliasing, G.Upscaling);
            G.Save();
        };
        row.AddChild(opt);
        return row;
    }

    void SetPaused(bool on)
    {
        _paused = on;
        _pause.Visible = on;
        GetTree().Paused = on;
        Player.InputEnabled = !on;
        Input.MouseMode = on ? Input.MouseModeEnum.Visible : Input.MouseModeEnum.Captured;
        if (!on) { _resetArmed = false; _resetButton.Text = "Reset progress"; }
    }

    // ================================================================== input

    public override void _UnhandledInput(InputEvent e)
    {
        if (e.IsActionPressed(GameInput.Pause))
        {
            if (_shopOpen) CloseShop();
            else SetPaused(!_paused);
            GetViewport().SetInputAsHandled();
            return;
        }
        if (_paused) return;

        if (e.IsActionPressed(GameInput.Interact))
        {
            if (_shopOpen) { CloseShop(); GetViewport().SetInputAsHandled(); return; }
            if (NearStation && Player.Grabber.Held == null)
            {
                OpenShop();
                GetViewport().SetInputAsHandled();
                return;
            }
        }

        if (!_shopOpen && e is InputEventMouseButton { Pressed: true } && Input.MouseMode != Input.MouseModeEnum.Captured)
        {
            Input.MouseMode = Input.MouseModeEnum.Captured;
            GetViewport().SetInputAsHandled();
        }
    }

    // ================================================================== per frame

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        _fullToastCooldown -= delta;

        _moneyShown = Mathf.Lerp(_moneyShown, G.Money, 1f - Mathf.Exp(-dt * 8f));
        if (Mathf.Abs(_moneyShown - G.Money) < 0.5f) _moneyShown = G.Money;
        _moneyLabel.Text = Mathf.RoundToInt(_moneyShown).ToString();

        var grab = Player.Grabber;
        bool inMenu = _shopOpen || _paused;
        _cross.Visible = !inMenu;
        _cross.Targeting = grab.Hover != null;
        _cross.Holding = grab.Held != null;

        if (inMenu) { _targetLabel.Text = _hintLabel.Text = _promptLabel.Text = ""; return; }

        if (grab.HoldingSnug)
        {
            var info = grab.Held.Info;
            _targetLabel.Text = $"{info.DisplayName}  ·  ${info.Value}";
            _hintLabel.Text = G.CanFit(grab.Held.Kind)
                ? "[E] pop it in the bag    [RMB] toss    let go to drop"
                : "Bag's full!  Toss it in a recycling bin, or sell your bag";
        }
        else if (grab.Hover != null && IsInstanceValid(grab.Hover))
        {
            var info = grab.Hover.Info;
            _targetLabel.Text = $"{info.DisplayName}  ·  ${info.Value}";
            _hintLabel.Text = G.ToggleGrab ? "[LMB] grab" : "Hold [LMB] to grab";
        }
        else
        {
            _targetLabel.Text = "";
            _hintLabel.Text = "";
        }

        _promptLabel.Text = NearStation && grab.Held == null
            ? "[E] Recycling Center  ·  sell & upgrade"
            : "";
    }

    void Refresh()
    {
        _bagLabel.Text = $"BAG  {G.BagUsed} / {G.BagCapacity}";
        _bagBar.MaxValue = G.BagCapacity;
        _bagBar.Value = G.BagUsed;
        _bagValueLabel.Text = G.Bag.Count == 0 ? "empty, go find some litter!" : $"worth ${G.BagValue}" + (G.BagFull ? $"  (+${G.FullBagBonus} full-bag bonus)" : "");
        _bagBar.Modulate = G.BagFull ? new Color(1f, 0.85f, 0.6f) : Colors.White;

        if (!_shopOpen) return;
        _shopBagInfo.Text = G.Bag.Count == 0
            ? "Your bag is empty."
            : $"{G.Bag.Count} pieces in your bag, worth ${G.BagValue}" + (G.BagFull ? $" + ${G.FullBagBonus} full-bag bonus!" : ".");
        _sellButton.Disabled = G.Bag.Count == 0;
        _sellButton.Text = G.Bag.Count == 0 ? "Sell bag" : $"Sell  ${G.BagValue + G.FullBagBonus}";

        foreach (var (def, info, buy) in _upgradeRows)
        {
            int lvl = G.Level(def.Id);
            var cost = G.NextCost(def.Id);
            string now = def.Format(G.Value(def.Id));
            string next = cost.HasValue ? $"  →  {def.Format(def.Values[lvl + 1])}" : "";
            info.Text = $"{def.Name}  (Lv {lvl + 1}/{def.MaxLevel + 1})\n{def.Description}  {now}{next}";
            buy.Text = cost.HasValue ? $"Buy  ${cost}" : "Maxed!";
            buy.Disabled = !cost.HasValue || G.Money < cost.Value;
        }
        _shopStats.Text = $"{G.LifetimeItems} pieces picked up  ·  ${G.LifetimeEarned} earned";
    }

    // ================================================================== feedback

    public void Toast(string text, double seconds = 3.5)
    {
        var panel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Modulate = new Color(1, 1, 1, 0) };
        var l = MakeLabel(text, 19);
        l.HorizontalAlignment = HorizontalAlignment.Center;
        l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        panel.AddChild(l);
        _toasts.AddChild(panel);
        var tw = panel.CreateTween();
        tw.TweenProperty(panel, "modulate:a", 1f, 0.25f);
        tw.TweenInterval(seconds);
        tw.TweenProperty(panel, "modulate:a", 0f, 0.5f);
        tw.TweenCallback(Callable.From(panel.QueueFree));
        while (_toasts.GetChildCount() > 4) _toasts.GetChild(0).QueueFree();
    }

    void Popup(string text, Color color, int size = 30)
    {
        var l = MakeLabel(text, size, color, true);
        l.HorizontalAlignment = HorizontalAlignment.Center;
        var vp = _root.GetViewportRect().Size;
        l.Size = new Vector2(300, 50);
        l.Position = new Vector2(vp.X * 0.5f - 150 + (float)GD.RandRange(-30, 30), vp.Y * 0.5f - 90);
        l.PivotOffset = new Vector2(150, 25);
        l.Scale = new Vector2(0.6f, 0.6f);
        _root.AddChild(l);
        var tw = l.CreateTween().SetParallel();
        tw.TweenProperty(l, "scale", Vector2.One, 0.3f).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
        tw.TweenProperty(l, "position:y", l.Position.Y - 70, 1.1f).SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Cubic);
        tw.TweenProperty(l, "modulate:a", 0f, 0.4f).SetDelay(0.75f);
        tw.Chain().TweenCallback(Callable.From(l.QueueFree));
    }

    void Bump(Control c)
    {
        c.Scale = new Vector2(1.08f, 1.08f);
        c.CreateTween().TweenProperty(c, "scale", Vector2.One, 0.35f).SetTrans(Tween.TransitionType.Elastic).SetEase(Tween.EaseType.Out);
    }

    void OnGrabbed(TrashItem t)
    {
        _cross.Pulse();
        if (!_toldBag)
        {
            _toldBag = true;
            Toast("Nice grab! Press [E] to pop it in your bag, or [Right Mouse] to toss it.", 5);
        }
    }

    void OnBagged(TrashKind k)
    {
        Popup($"+ {TrashCatalog.Get(k).DisplayName}", new Color("fff4e0"), 22);
        Bump(_bagPanel);
        if (!_toldSell)
        {
            _toldSell = true;
            Toast("Fill your bag, then sell it at the RECYCLE stand by the fountain.", 5);
        }
        if (G.BagFull) Toast("Bag's full! Time to visit the Recycling Center.", 4);
    }

    void OnBagFullAttempt()
    {
        if (_fullToastCooldown > 0) return;
        _fullToastCooldown = 4;
        Toast("No more room in the bag. Sell it, or toss this straight into a recycling bin!", 4);
    }

    void OnSold(int items, int coins, int bonus)
    {
        Sfx.Play(Sound.Coins, -2f, 0f);
        Popup($"+${coins}", UiTheme.Gold, 44);
        Toast(bonus > 0 ? $"Sold {items} pieces for ${coins}, including a ${bonus} full-bag bonus!" : $"Sold {items} pieces for ${coins}. Lovely.", 3.5);
    }

    void OnDirectSold(int coins, TrashKind k)
    {
        Popup($"+${coins}  Nice shot!", UiTheme.Gold, 30);
    }

    void OnUpgraded(UpgradeId id)
    {
        Sfx.Play(Sound.Purchase, -4f, 0f);
        Toast($"{GameState.Def(id).Name} upgraded!", 2.5);
    }
}
