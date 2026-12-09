using System.Collections.Generic;
using Godot;

namespace CozyTrash;

/// <summary>One mesh piece of a trash model, relative to the item's origin.</summary>
public sealed class TrashPart
{
    public Mesh Mesh;
    public Material Material;   // null = use the mesh's own materials
    public Transform3D Local = Transform3D.Identity;
}

/// <summary>A way the item can lie on the ground.</summary>
/// <param name="Lift">Distance from the body origin down to the ground in this pose.</param>
/// <param name="Footprint">Rough horizontal radius, used to stack items into heaps.</param>
public readonly record struct RestPose(Basis Basis, float Lift, float Footprint, float Weight);

/// <summary>
/// A pre-built look for one kind of trash (meshes, collision shape, resting poses).
/// Variants are generated once and shared by every item that uses them, so thousands
/// of items cost a handful of meshes and can be drawn with MultiMesh.
/// </summary>
public sealed class TrashVariant
{
    public TrashKind Kind;
    public int Index;
    public readonly List<TrashPart> Parts = new();

    /// <summary>
    /// What a dormant (far, non-physical) copy is drawn with: for placeholders one merged
    /// low-poly, vertex-coloured mesh; for your own models the same parts as up close.
    /// </summary>
    public readonly List<TrashPart> DormantParts = new();
    public readonly List<RestPose> Poses = new();
    public Shape3D Shape;
    public Vector3 GripPoint;
    public float Radius = 0.05f;

    public TrashInfo Info => TrashCatalog.Get(Kind);

    public void Add(Mesh mesh, Material mat, Vector3 pos = default, Vector3 rotDeg = default)
    {
        var basis = Basis.FromEuler(rotDeg * (Mathf.Pi / 180f));
        Parts.Add(new TrashPart { Mesh = mesh, Material = mat, Local = new Transform3D(basis, pos) });
    }

    public void Pose(Basis basis, float lift, float footprint, float weight = 1f)
        => Poses.Add(new RestPose(basis, lift, footprint, weight));

    public RestPose PickPose(RandomNumberGenerator rng)
    {
        if (Poses.Count == 0) return new RestPose(Basis.Identity, 0.05f, 0.08f, 1);
        float total = 0;
        foreach (var p in Poses) total += p.Weight;
        float r = rng.Randf() * total;
        foreach (var p in Poses)
        {
            r -= p.Weight;
            if (r <= 0) return p;
        }
        return Poses[^1];
    }

    // common pose shortcuts
    public static readonly Basis Upright = Basis.Identity;
    public static readonly Basis OnSideX = new(Vector3.Right, Mathf.Pi * 0.5f);    // local Y -> lying along Z
    public static readonly Basis OnSideZ = new(Vector3.Back, Mathf.Pi * 0.5f);     // local Y -> lying along X
}
