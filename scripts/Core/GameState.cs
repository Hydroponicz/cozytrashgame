using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;

namespace CozyTrash;

public enum UpgradeId { Bag, Reach, Grip, Shoes }

public sealed class UpgradeDef
{
    public UpgradeId Id;
    public string Name;
    public string Description;
    public float[] Values;   // value at each level (index 0 = starting level)
    public int[] Costs;      // Costs[i] = price to go from level i to level i+1
    public Func<float, string> Format;
    public int MaxLevel => Values.Length - 1;
}

/// <summary>Money, bag contents, upgrades and settings. Saved to user://save.json.</summary>
public partial class GameState : Node
{
    const string SavePath = "user://save.json";

    public static GameState Instance { get; private set; }

    public static readonly UpgradeDef[] Upgrades =
    {
        new()
        {
            Id = UpgradeId.Bag, Name = "Bigger Bag", Description = "Carry more trash per trip.",
            Values = new[] { 10f, 15f, 22f, 30f, 40f, 55f }, Costs = new[] { 25, 60, 120, 220, 400 },
            Format = v => $"{v:0} slots",
        },
        new()
        {
            Id = UpgradeId.Reach, Name = "Long Grabber", Description = "The shaft telescopes further out.",
            Values = new[] { 2.6f, 3.2f, 3.9f, 4.7f, 5.6f }, Costs = new[] { 30, 75, 160, 320 },
            Format = v => $"{v:0.0} m",
        },
        new()
        {
            Id = UpgradeId.Grip, Name = "Snappy Spring", Description = "Tongs shoot out and reel in faster.",
            Values = new[] { 7f, 10f, 14f, 19f }, Costs = new[] { 20, 60, 140 },
            Format = v => $"{v / 7f * 100f:0}% snap",
        },
        new()
        {
            Id = UpgradeId.Shoes, Name = "Comfy Shoes", Description = "Stroll around the block faster.",
            Values = new[] { 4.0f, 4.6f, 5.2f, 5.9f }, Costs = new[] { 35, 90, 200 },
            Format = v => $"{v:0.0} m/s",
        },
    };

    public static UpgradeDef Def(UpgradeId id) => Upgrades.First(u => u.Id == id);

    public int Money { get; private set; }
    public int LifetimeItems { get; private set; }
    public int LifetimeEarned { get; private set; }
    public bool ToggleGrab { get; set; }
    public float MouseSensitivity { get; set; } = 0.0022f;
    public AaMode AntiAliasing { get; set; } = AaMode.Msaa4Smaa;
    public UpscaleMode Upscaling { get; set; } = UpscaleMode.Native;
    public float Brightness { get; set; } = 1f;
    public TrashAmount TrashAmount { get; set; } = TrashAmount.Insane;

    readonly List<TrashKind> _bag = new();
    readonly Dictionary<UpgradeId, int> _levels = new();

    public IReadOnlyList<TrashKind> Bag => _bag;

    /// <summary>Any value changed (money, bag, upgrades).</summary>
    public event Action Changed;
    public event Action<TrashKind> ItemBagged;
    public event Action<int, int, int> BagSold;  // items, coins, bonus
    public event Action<int, TrashKind> DirectSold; // coins, kind (thrown into a bin)
    public event Action<UpgradeId> Upgraded;

    public override void _EnterTree()
    {
        Instance = this;
        Load();
    }

    public override void _ExitTree()
    {
        Save();
        if (Instance == this) Instance = null;
    }

    // ---------------------------------------------------------------- upgrades

    public int Level(UpgradeId id) => _levels.TryGetValue(id, out var l) ? l : 0;

    public float Value(UpgradeId id)
    {
        var d = Def(id);
        return d.Values[Math.Clamp(Level(id), 0, d.MaxLevel)];
    }

    public int? NextCost(UpgradeId id)
    {
        var d = Def(id);
        int l = Level(id);
        return l < d.MaxLevel ? d.Costs[l] : null;
    }

    public bool TryBuy(UpgradeId id)
    {
        var cost = NextCost(id);
        if (cost == null || Money < cost.Value) return false;
        Money -= cost.Value;
        _levels[id] = Level(id) + 1;
        Upgraded?.Invoke(id);
        Changed?.Invoke();
        Save();
        return true;
    }

    // ---------------------------------------------------------------- bag

    public int BagCapacity => (int)Value(UpgradeId.Bag);
    public int BagUsed => _bag.Sum(k => TrashCatalog.Get(k).BagSlots);
    public int BagValue => _bag.Sum(k => TrashCatalog.Get(k).Value);
    public bool BagFull => BagUsed >= BagCapacity;
    public float BagFill => BagCapacity <= 0 ? 0 : Math.Clamp(BagUsed / (float)BagCapacity, 0f, 1f);

    /// <summary>Little reward for selling a completely full bag.</summary>
    public int FullBagBonus => BagFull ? (int)Math.Ceiling(BagValue * 0.15f) : 0;

    public bool CanFit(TrashKind k) => BagUsed + TrashCatalog.Get(k).BagSlots <= BagCapacity;

    public bool TryBag(TrashKind k)
    {
        if (!CanFit(k)) return false;
        _bag.Add(k);
        LifetimeItems++;
        ItemBagged?.Invoke(k);
        Changed?.Invoke();
        return true;
    }

    public int SellBag()
    {
        if (_bag.Count == 0) return 0;
        int items = _bag.Count;
        int bonus = FullBagBonus;
        int total = BagValue + bonus;
        _bag.Clear();
        Money += total;
        LifetimeEarned += total;
        BagSold?.Invoke(items, total, bonus);
        Changed?.Invoke();
        Save();
        return total;
    }

    /// <summary>Trash tossed straight into the recycling bins sells on the spot.</summary>
    public void SellDirect(TrashKind k)
    {
        int v = TrashCatalog.Get(k).Value;
        Money += v;
        LifetimeEarned += v;
        LifetimeItems++;
        DirectSold?.Invoke(v, k);
        Changed?.Invoke();
    }

    // ---------------------------------------------------------------- save / load

    sealed class SaveData
    {
        public int Money { get; set; }
        public int LifetimeItems { get; set; }
        public int LifetimeEarned { get; set; }
        public bool ToggleGrab { get; set; }
        public float MouseSensitivity { get; set; }
        public int AntiAliasing { get; set; } = (int)AaMode.Msaa4Smaa;
        public int Upscaling { get; set; }
        public float Brightness { get; set; } = 1f;
        public int TrashAmount { get; set; } = (int)CozyTrash.TrashAmount.Insane;
        public List<int> Bag { get; set; } = new();
        public Dictionary<string, int> Levels { get; set; } = new();
    }

    public void Save()
    {
        var data = new SaveData
        {
            Money = Money,
            LifetimeItems = LifetimeItems,
            LifetimeEarned = LifetimeEarned,
            ToggleGrab = ToggleGrab,
            MouseSensitivity = MouseSensitivity,
            AntiAliasing = (int)AntiAliasing,
            Upscaling = (int)Upscaling,
            Brightness = Brightness,
            TrashAmount = (int)TrashAmount,
            Bag = _bag.Select(k => (int)k).ToList(),
            Levels = _levels.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value),
        };
        using var f = FileAccess.Open(SavePath, FileAccess.ModeFlags.Write);
        f?.StoreString(JsonSerializer.Serialize(data));
    }

    void Load()
    {
        if (!FileAccess.FileExists(SavePath)) return;
        try
        {
            using var f = FileAccess.Open(SavePath, FileAccess.ModeFlags.Read);
            var data = JsonSerializer.Deserialize<SaveData>(f.GetAsText());
            if (data == null) return;
            Money = data.Money;
            LifetimeItems = data.LifetimeItems;
            LifetimeEarned = data.LifetimeEarned;
            ToggleGrab = data.ToggleGrab;
            if (data.MouseSensitivity > 0) MouseSensitivity = data.MouseSensitivity;
            if (System.Enum.IsDefined(typeof(AaMode), data.AntiAliasing)) AntiAliasing = (AaMode)data.AntiAliasing;
            if (System.Enum.IsDefined(typeof(UpscaleMode), data.Upscaling)) Upscaling = (UpscaleMode)data.Upscaling;
            if (System.Enum.IsDefined(typeof(TrashAmount), data.TrashAmount)) TrashAmount = (TrashAmount)data.TrashAmount;
            if (data.Brightness > 0) Brightness = Mathf.Clamp(data.Brightness, 0.5f, 1.5f);
            _bag.Clear();
            foreach (var k in data.Bag)
                if (Enum.IsDefined(typeof(TrashKind), k)) _bag.Add((TrashKind)k);
            _levels.Clear();
            foreach (var kv in data.Levels)
                if (Enum.TryParse<UpgradeId>(kv.Key, out var id))
                    _levels[id] = Math.Clamp(kv.Value, 0, Def(id).MaxLevel);
        }
        catch (Exception e)
        {
            GD.PushWarning($"Could not read save file: {e.Message}");
        }
    }

    public void ResetProgress()
    {
        Money = 0;
        LifetimeItems = 0;
        LifetimeEarned = 0;
        _bag.Clear();
        _levels.Clear();
        Changed?.Invoke();
        Save();
    }
}
