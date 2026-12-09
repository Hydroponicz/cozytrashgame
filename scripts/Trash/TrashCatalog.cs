using System.Collections.Generic;
using Godot;

namespace CozyTrash;

public enum TrashKind
{
    StyrofoamCup,
    SodaCan,
    PlasticBottle,
    PlasticBag,
    SnackWrapper,
    GlassBottle,
    JuiceBox,
    PizzaBox,
    Newspaper,
    TakeoutBox,
    CardboardBox,
}

public enum ImpactSound { Soft, Metal, Plastic, Rustle, Glass }

/// <summary>Gameplay data for one kind of trash. Tweak values here to rebalance.</summary>
public sealed class TrashInfo
{
    public TrashKind Kind;
    public string DisplayName;
    public int Value;          // coins when sold
    public int BagSlots = 1;   // how much room it takes in the bag
    public float Mass;
    public float Bounce;
    public float Friction = 0.8f;
    public float LinearDamp;
    public float AngularDamp = 0.6f;
    public float WindFactor;   // how much gusts push it around (0 = not at all)
    public float SpawnWeight;
    public ImpactSound Sound;

    /// <summary>
    /// Drop a scene at this path to replace the placeholder model. The scene's root
    /// should be a Node3D holding your meshes; if it has a CollisionShape3D child
    /// named "Collision" that shape is used instead of the placeholder shape.
    /// </summary>
    public string ScenePath;
}

public static class TrashCatalog
{
    static readonly Dictionary<TrashKind, TrashInfo> Infos = new()
    {
        [TrashKind.StyrofoamCup] = new TrashInfo
        {
            Kind = TrashKind.StyrofoamCup, DisplayName = "Styrofoam Cup", Value = 2,
            Mass = 0.06f, Bounce = 0.15f, LinearDamp = 0.4f, WindFactor = 0.35f, SpawnWeight = 3f,
            Sound = ImpactSound.Soft, ScenePath = "res://assets/trash/styrofoam_cup.tscn",
        },
        [TrashKind.SodaCan] = new TrashInfo
        {
            Kind = TrashKind.SodaCan, DisplayName = "Soda Can", Value = 6,
            Mass = 0.12f, Bounce = 0.3f, Friction = 0.6f, LinearDamp = 0.1f, SpawnWeight = 2.2f,
            Sound = ImpactSound.Metal, ScenePath = "res://assets/trash/soda_can.tscn",
        },
        [TrashKind.PlasticBottle] = new TrashInfo
        {
            Kind = TrashKind.PlasticBottle, DisplayName = "Plastic Bottle", Value = 4, BagSlots = 2,
            Mass = 0.1f, Bounce = 0.35f, LinearDamp = 0.15f, WindFactor = 0.1f, SpawnWeight = 1.6f,
            Sound = ImpactSound.Plastic, ScenePath = "res://assets/trash/plastic_bottle.tscn",
        },
        [TrashKind.PlasticBag] = new TrashInfo
        {
            Kind = TrashKind.PlasticBag, DisplayName = "Plastic Bag", Value = 1,
            Mass = 0.03f, Bounce = 0.0f, Friction = 1.0f, LinearDamp = 2.2f, AngularDamp = 2f,
            WindFactor = 1.0f, SpawnWeight = 1.4f,
            Sound = ImpactSound.Rustle, ScenePath = "res://assets/trash/plastic_bag.tscn",
        },
        [TrashKind.SnackWrapper] = new TrashInfo
        {
            Kind = TrashKind.SnackWrapper, DisplayName = "Snack Wrapper", Value = 2,
            Mass = 0.03f, Bounce = 0.05f, Friction = 1.0f, LinearDamp = 1.2f, AngularDamp = 1.5f,
            WindFactor = 0.7f, SpawnWeight = 2f,
            Sound = ImpactSound.Rustle, ScenePath = "res://assets/trash/snack_wrapper.tscn",
        },
        [TrashKind.GlassBottle] = new TrashInfo
        {
            Kind = TrashKind.GlassBottle, DisplayName = "Glass Bottle", Value = 5, BagSlots = 2,
            Mass = 0.3f, Bounce = 0.25f, Friction = 0.5f, LinearDamp = 0.1f, SpawnWeight = 1.0f,
            Sound = ImpactSound.Glass, ScenePath = "res://assets/trash/glass_bottle.tscn",
        },
        [TrashKind.JuiceBox] = new TrashInfo
        {
            Kind = TrashKind.JuiceBox, DisplayName = "Juice Box", Value = 2,
            Mass = 0.04f, Bounce = 0.1f, LinearDamp = 0.3f, WindFactor = 0.2f, SpawnWeight = 1.4f,
            Sound = ImpactSound.Soft, ScenePath = "res://assets/trash/juice_box.tscn",
        },
        [TrashKind.PizzaBox] = new TrashInfo
        {
            Kind = TrashKind.PizzaBox, DisplayName = "Pizza Box", Value = 3, BagSlots = 2,
            Mass = 0.2f, Bounce = 0.05f, Friction = 0.9f, LinearDamp = 0.8f, AngularDamp = 1.2f,
            WindFactor = 0.3f, SpawnWeight = 0.8f,
            Sound = ImpactSound.Soft, ScenePath = "res://assets/trash/pizza_box.tscn",
        },
        [TrashKind.Newspaper] = new TrashInfo
        {
            Kind = TrashKind.Newspaper, DisplayName = "Crumpled Newspaper", Value = 1,
            Mass = 0.05f, Bounce = 0.05f, Friction = 0.9f, LinearDamp = 1f, AngularDamp = 1f,
            WindFactor = 0.8f, SpawnWeight = 1.5f,
            Sound = ImpactSound.Rustle, ScenePath = "res://assets/trash/newspaper.tscn",
        },
        [TrashKind.TakeoutBox] = new TrashInfo
        {
            Kind = TrashKind.TakeoutBox, DisplayName = "Takeout Box", Value = 2,
            Mass = 0.05f, Bounce = 0.1f, LinearDamp = 0.5f, WindFactor = 0.3f, SpawnWeight = 1.2f,
            Sound = ImpactSound.Soft, ScenePath = "res://assets/trash/takeout_box.tscn",
        },
        [TrashKind.CardboardBox] = new TrashInfo
        {
            Kind = TrashKind.CardboardBox, DisplayName = "Cardboard Box", Value = 4, BagSlots = 3,
            Mass = 0.5f, Bounce = 0.05f, Friction = 0.9f, LinearDamp = 0.3f, AngularDamp = 0.8f,
            SpawnWeight = 0.5f,
            Sound = ImpactSound.Soft, ScenePath = "res://assets/trash/cardboard_box.tscn",
        },
    };

    public static TrashInfo Get(TrashKind kind) => Infos[kind];

    public static IEnumerable<TrashInfo> All => Infos.Values;

    public static TrashKind PickWeighted(RandomNumberGenerator rng)
    {
        float total = 0;
        foreach (var i in Infos.Values) total += i.SpawnWeight;
        float r = rng.Randf() * total;
        foreach (var i in Infos.Values)
        {
            r -= i.SpawnWeight;
            if (r <= 0) return i.Kind;
        }
        return TrashKind.StyrofoamCup;
    }
}
