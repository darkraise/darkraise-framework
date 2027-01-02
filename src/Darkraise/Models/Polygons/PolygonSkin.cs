using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.Imaging;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Polygons;

/// <summary>A bone of a <see cref="PolygonSkin"/>, where it is at rest.</summary>
/// <param name="Name">Its name, which no other bone has.</param>
/// <param name="Parent">The number of the bone it hangs on, or -1.</param>
/// <param name="Place">Where its joint is, in the mesh's metres.</param>
/// <param name="Turn">
/// What takes its own axes to where they point in the mesh's space, Z up, whatever it hangs on. Most programs lay a bone
/// along its own Y.
/// </param>
[Experimental("DRMODEL001")]
public sealed record PolygonBone(string Name, int Parent, Vector3 Place, Quaternion Turn);

/// <summary>The bones of a <see cref="PolygonMesh"/> at rest, and how much each point goes with which.</summary>
[Experimental("DRMODEL001")]
public sealed class PolygonSkin
{
    /// <summary>The bones; one may stand before the one it hangs on.</summary>
    public required IReadOnlyList<PolygonBone> Bones { get; init; }

    /// <summary>
    /// The name of the empty node that the bones hang on in a file. Clips that find a bone by its path need the one they were
    /// made with.
    /// </summary>
    public string Armature { get; init; } = UsualArmature;

    /// <summary>
    /// For each point of the mesh up to four bones and their weights, which sum to 1, or no weight at all for a point that no
    /// bone moves.
    /// </summary>
    public required ReadOnlyMemory<JointInfluences> Weights { get; init; }

    /// <summary>How far the weights of a point may be from 1 together.</summary>
    internal const float Off = 0.001f;

    internal const string UsualArmature = "Armature";

    /// <summary>How many bones can be told apart, and one number is left for the points without any.</summary>
    internal const int MostBones = ushort.MaxValue;

    /// <summary>The turn of each bone, of length 1.</summary>
    /// <exception cref="ArgumentException">A bone has none.</exception>
    internal DoubleTurn[] Turns() =>
        [
            .. Bones.Select(bone =>
                DoubleTurn.Of(bone.Turn) ?? throw new ArgumentException($"The bone '{bone.Name}' has no turn: {bone.Turn}.")
            ),
        ];

    /// <summary>Where a bone is and how it is turned as its parent sees it; one without a parent as the mesh sees it.</summary>
    internal (Double3 Place, DoubleTurn Turn) OnParent(int bone, DoubleTurn[] turns)
    {
        (_, int parent, Vector3 at, _) = Bones[bone];
        var place = new Double3(at);
        if (parent < 0)
            return (place, turns[bone]);
        DoubleTurn back = turns[parent].Back;
        return (back.Turned(place - new Double3(Bones[parent].Place)), back * turns[bone]);
    }

    /// <summary>What a step says that needs bones and finds none.</summary>
    internal const string None = "the mesh has no bones";

    /// <summary>The four bones of a point and their weights; one of weight 0 counts for nothing.</summary>
    internal static FourWeights Of(JointInfluences at)
    {
        FourWeights four = default;
        four[0] = (at.Joint0, at.Weights.X);
        four[1] = (at.Joint1, at.Weights.Y);
        four[2] = (at.Joint2, at.Weights.Z);
        four[3] = (at.Joint3, at.Weights.W);
        return four;
    }

    /// <summary>
    /// The side of the figure that a bone is on by its name, or by that of the nearest bone above it that tells one: 1 for the left,
    /// -1 for the right, 0 for neither.
    /// </summary>
    /// <param name="bone">The number of the bone.</param>
    public int SideOf(int bone)
    {
        // A bone may stand before the one it hangs on, but a chain is never longer than there are bones.
        for (int left = Bones.Count; bone >= 0 && left > 0; left--, bone = Bones[bone].Parent)
        {
            if (FigureBones.SideOf(Bones[bone].Name) is not 0 and int side)
                return side;
        }

        return 0;
    }

    /// <summary>The number of the bone of a name.</summary>
    internal int Number(string name)
    {
        for (int i = 0; i < Bones.Count; i++)
        {
            if (Bones[i].Name == name)
                return i;
        }

        string nearest = FileNode.Nearest(name, [.. Bones.Select(bone => bone.Name)]);
        throw new MalformedFileException($"there is no bone named '{name}'; the nearest is '{nearest}'");
    }

    /// <summary>Which bones are some, or hang on them.</summary>
    /// <param name="bones">The numbers of those.</param>
    /// <param name="order">All bones, each after the one it hangs on.</param>
    internal bool[] Under(ReadOnlySpan<int> bones, int[] order)
    {
        bool[] under = new bool[Bones.Count];
        foreach (int bone in bones)
            under[bone] = true;
        foreach (int bone in order)
            under[bone] |= Bones[bone].Parent >= 0 && under[Bones[bone].Parent];
        return under;
    }

    /// <summary>How many points no bone moves.</summary>
    public int Unweighted
    {
        get
        {
            int count = 0;
            foreach (JointInfluences at in Weights.Span)
                count += at.Weights == Vector4.Zero ? 1 : 0;
            return count;
        }
    }

    /// <summary>What does not fit in these bones and weights, or null.</summary>
    /// <param name="points">How many points the mesh has.</param>
    internal string? Wrong(int points)
    {
        if (Bones.Count == 0)
            return "one bone at least is needed";
        if (WrongBone(Bones) is (int bone, string what))
            return $"bone {bone} {what}";
        if (Weights.Length != points)
            return $"the mesh has {points} points, here are the weights of {Weights.Length}";
        for (int point = 0; point < points; point++)
        {
            if (WrongWeights(Weights.Span[point], Bones.Count) is string wrong)
                return $"point {point} {wrong}";
        }

        return null;
    }

    /// <summary>The first bone that is wrong and what is wrong with it, or null.</summary>
    internal static (int Bone, string What)? WrongBone(IReadOnlyList<PolygonBone> bones)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < bones.Count; i++)
        {
            PolygonBone bone = bones[i];
            if (string.IsNullOrEmpty(bone.Name) || !names.Add(bone.Name))
                return (i, "has no name of its own");
            if (bone.Parent < -1 || bone.Parent >= bones.Count)
                return (i, $"hangs on bone {bone.Parent}, which is not there");
            Vector3 far = Vector3.Abs(bone.Place);
            if (!(MathF.Max(far.X, MathF.Max(far.Y, far.Z)) <= PolygonMeshFile.Largest))
                return (i, "lies nowhere, or too far out");
            if (!(MathF.Abs(bone.Turn.LengthSquared() - 1) <= 0.01f))
                return (i, "has a turn that is none");
        }

        int[] order = ParentsFirst(bones);
        if (order.Length == bones.Count)
            return null;
        int loop = Enumerable.Range(0, bones.Count).Except(order).First();
        return (loop, "hangs on itself over its parents");
    }

    /// <summary>What is wrong with the weights of a point, or null.</summary>
    internal static string? WrongWeights(JointInfluences at, int bones)
    {
        Vector4 weights = at.Weights;
        float sum = weights.X + weights.Y + weights.Z + weights.W;
        if (!(Vector4.Min(weights, Vector4.Zero) == Vector4.Zero && sum <= 1 + Off))
            return "has a weight that is no number from 0 to 1, or more than 1 together";
        if (sum < 1 - Off && weights != Vector4.Zero)
            return "has weights that do not sum to 1";
        return Math.Max(Math.Max(at.Joint0, at.Joint1), Math.Max(at.Joint2, at.Joint3)) >= bones
            ? "goes with a bone that is not there"
            : null;
    }

    /// <summary>The numbers of the bones, each after the one it hangs on; those of a loop, and what hangs on it, are left out.</summary>
    internal static int[] ParentsFirst(IReadOnlyList<PolygonBone> bones)
    {
        var under = new List<int>[bones.Count];
        var order = new List<int>(bones.Count);
        for (int i = 0; i < bones.Count; i++)
        {
            int parent = bones[i].Parent;
            if (parent < 0)
                order.Add(i);
            else
                (under[parent] ??= []).Add(i);
        }

        for (int next = 0; next < order.Count; next++)
        {
            if (under[order[next]] is List<int> children)
                order.AddRange(children);
        }

        return [.. order];
    }

    /// <summary>The same weights with no bone named twice, as readers of other programs expect them.</summary>
    internal static JointInfluences Once(JointInfluences at)
    {
        Span<ushort> bones = [at.Joint0, at.Joint1, at.Joint2, at.Joint3];
        Vector4 weights = at.Weights;
        for (int i = 1; i < bones.Length; i++)
        {
            int first = bones[..i].IndexOf(bones[i]);
            if (first < 0 || weights[i] == 0)
                continue;
            weights[first] += weights[i];
            (bones[i], weights[i]) = (0, 0);
        }

        return new JointInfluences(bones[0], bones[1], bones[2], bones[3], weights);
    }

    /// <summary>The same bones with the weights of other points.</summary>
    internal PolygonSkin With(ReadOnlyMemory<JointInfluences> weights) =>
        new()
        {
            Bones = Bones,
            Armature = Armature,
            Weights = weights,
        };

    /// <summary>The same weights with each bone somewhere else.</summary>
    internal PolygonSkin With(Func<PolygonBone, PolygonBone> moved) =>
        new()
        {
            Bones = [.. Bones.Select(moved)],
            Armature = Armature,
            Weights = Weights,
        };

    /// <summary>
    /// The weights once some points stand for others: one that does gets the mean of all that stand with it, without those that
    /// no bone moves.
    /// </summary>
    /// <param name="stands">For each point the one that stands for it now.</param>
    internal PolygonSkin Joined(ReadOnlySpan<int> stands)
    {
        ReadOnlySpan<JointInfluences> old = Weights.Span;
        JointInfluences[] joined = old.ToArray();
        var others = new Dictionary<int, List<int>>();
        for (int point = 0; point < stands.Length; point++)
        {
            int one = stands[point];
            if (one != point && old[one] != old[point])
                others.TryAdd(one, []);
        }

        for (int point = 0; point < stands.Length; point++)
        {
            if (others.TryGetValue(stands[point], out List<int>? all))
                all.Add(point);
        }

        var mix = new SkinMix();
        foreach ((int one, List<int> all) in others)
        {
            foreach (int point in all)
                mix.Add(old[point]);
            joined[one] = mix.Take();
        }

        return With(joined);
    }
}

/// <summary>The bones of a point with their weights.</summary>
[InlineArray(4)]
internal struct FourWeights
{
    private (int Bone, float Weight) _first;
}

/// <summary>
/// Adds the weights of several points up to those of one: the four strongest bones, the strongest first and of equal ones the
/// lower number, summing to 1.
/// </summary>
internal sealed class SkinMix
{
    private readonly List<(ushort Bone, double Weight)> _sum = [];

    /// <summary>Takes the weights of a point, <paramref name="share"/> times.</summary>
    public void Add(JointInfluences at, double share = 1)
    {
        Add(at.Joint0, at.Weights.X * share);
        Add(at.Joint1, at.Weights.Y * share);
        Add(at.Joint2, at.Weights.Z * share);
        Add(at.Joint3, at.Weights.W * share);
    }

    /// <summary>Takes the weight of one bone; what is no number above 0 counts for nothing.</summary>
    public void Add(ushort bone, double weight)
    {
        if (!(weight > 0) || double.IsInfinity(weight))
            return;
        foreach (ref (ushort Bone, double Weight) one in CollectionsMarshal.AsSpan(_sum))
        {
            if (one.Bone == bone)
            {
                one.Weight += weight;
                return;
            }
        }

        _sum.Add((bone, weight));
    }

    /// <summary>What was added since the last call, or no weight at all when that was nothing.</summary>
    public JointInfluences Take()
    {
        _sum.Sort(static (a, b) => a.Weight != b.Weight ? b.Weight.CompareTo(a.Weight) : a.Bone.CompareTo(b.Bone));
        double all = 0;
        for (int i = 0; i < Math.Min(4, _sum.Count); i++)
            all += _sum[i].Weight;
        (ushort Bone, float Weight) At(int i) => i < _sum.Count ? (_sum[i].Bone, (float)(_sum[i].Weight / all)) : default;
        (ushort a, float w) = At(0);
        (ushort b, float x) = At(1);
        (ushort c, float y) = At(2);
        (ushort d, float z) = At(3);
        _sum.Clear();
        return new JointInfluences(a, b, c, d, new Vector4(w, x, y, z));
    }
}
