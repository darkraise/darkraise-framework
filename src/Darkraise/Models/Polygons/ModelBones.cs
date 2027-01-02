using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Models.Editing;

namespace Darkraise.Models.Polygons;

/// <summary>
/// The bones of a model: the joints of the skins it draws with, the nodes between them, and those without a mesh that hang
/// on one, as the ends of fingers do.
/// </summary>
[Experimental("DRMODEL001")]
internal sealed class ModelBones
{
    private readonly int[] _numberOf;
    private readonly int[] _nearest;
    private readonly int[] _nodeOf;
    private readonly int[] _order;
    private readonly int[] _parents;

    private ModelBones(
        IReadOnlyList<PolygonBone> bones,
        string armature,
        int[] numberOf,
        int[] nearest,
        int[] order,
        int[] parents
    )
    {
        Bones = bones;
        Armature = armature;
        _numberOf = numberOf;
        _nearest = nearest;
        (_order, _parents) = (order, parents);
        _nodeOf = [.. Enumerable.Range(0, numberOf.Length).Where(node => numberOf[node] >= 0)];
    }

    public IReadOnlyList<PolygonBone> Bones { get; }

    /// <summary>The name of the node that the bones hang on, or the usual one when they hang on none, or on several.</summary>
    public string Armature { get; }

    /// <summary>The number of the bone that a node of the model is, or hangs on, or -1.</summary>
    public int Of(int node) => _numberOf[node] >= 0 ? _numberOf[node] : _nearest[node];

    /// <summary>The node of the model that a bone is.</summary>
    public int Node(int bone) => _nodeOf[bone];

    /// <summary>The node that a node of the model hangs on, or -1.</summary>
    public int ParentOf(int node) => _parents[node];

    /// <summary>Where all nodes are, each by its own transform on the node it hangs on.</summary>
    public void World(ReadOnlySpan<Matrix4x4> local, Span<Matrix4x4> world)
    {
        foreach (int node in _order)
            world[node] = _parents[node] < 0 ? local[node] : local[node] * world[_parents[node]];
    }

    /// <summary>Whether a joint is the very mesh its skin bends: the FBX reader gives points without a bone to it.</summary>
    public static bool IsItsMesh(Model model, int joint, int skin) =>
        model.Nodes[joint].Mesh is not null && model.Nodes[joint].Skin == skin;

    /// <summary>Finds them.</summary>
    /// <param name="model">The model.</param>
    /// <param name="skins">The numbers of the skins it draws with, all of them whole.</param>
    /// <param name="world">Where each node is at rest.</param>
    /// <param name="limits">The limits to hold.</param>
    public static ModelBones Find(Model model, IEnumerable<int> skins, Matrix4x4[] world, PolygonLimits limits)
    {
        bool[] isJoint = new bool[model.Nodes.Count];
        foreach (int skin in skins)
        {
            foreach (int joint in model.Skins[skin].Joints)
                isJoint[joint] |= !IsItsMesh(model, joint, skin);
        }

        return Of(model, isJoint, world, limits);
    }

    /// <summary>Finds those of a model that is a skeleton alone: the nodes without a mesh that its clips move.</summary>
    /// <param name="model">The model.</param>
    /// <param name="world">Where each node is at rest.</param>
    /// <param name="limits">The limits to hold.</param>
    public static ModelBones Moved(Model model, Matrix4x4[] world, PolygonLimits limits)
    {
        bool[] isJoint = new bool[model.Nodes.Count];
        foreach (AnimationChannel channel in model.Animations.SelectMany(clip => clip.Channels))
        {
            if ((uint)channel.Node < (uint)isJoint.Length)
                isJoint[channel.Node] = model.Nodes[channel.Node].Mesh is null;
        }

        return Of(model, isJoint, world, limits);
    }

    private static ModelBones Of(Model model, bool[] isJoint, Matrix4x4[] world, PolygonLimits limits)
    {
        int count = model.Nodes.Count;
        bool[] carries = Carriers(model, isJoint);
        int[] order = ParentsFirst(model, out int[] parents);
        bool[] isUnder = new bool[count];
        bool[] isBone = new bool[count];
        int bones = 0;
        foreach (int node in order)
        {
            int parent = parents[node];
            isUnder[node] = parent >= 0 && (isJoint[parent] || isUnder[parent]);
            isBone[node] = isJoint[node] || (isUnder[node] && (carries[node] || model.Nodes[node].Mesh is null));
            bones += isBone[node] ? 1 : 0;
        }

        int most = Math.Min(limits.MaxBones, PolygonSkin.MostBones);
        if (bones > most)
            throw new ModelLimitExceededException($"the model has {bones} bones, allowed are {most}");

        int[] numberOf = new int[count];
        int number = 0;
        for (int node = 0; node < count; node++)
            numberOf[node] = isBone[node] ? number++ : -1;
        int[] nearest = new int[count];
        foreach (int node in order)
        {
            int parent = parents[node];
            nearest[node] =
                parent < 0 ? -1
                : numberOf[parent] >= 0 ? numberOf[parent]
                : nearest[parent];
        }

        var made = new PolygonBone[bones];
        var names = new HashSet<string>(StringComparer.Ordinal);
        var numbers = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int node = 0; node < count; node++)
        {
            if (!isBone[node])
                continue;
            string name = PolygonModel.OwnName(PolygonModel.CleanName(model.Nodes[node].Name, "bone"), names, numbers);
            Vector3 place = PolygonMesh.ZUp(world[node].Translation);
            Vector3 far = Vector3.Abs(place);
            if (!(MathF.Max(far.X, MathF.Max(far.Y, far.Z)) <= PolygonMeshFile.Largest))
                throw new MalformedFileException($"the bone '{name}' of the model lies nowhere, or too far out");
            made[numberOf[node]] = new PolygonBone(name, nearest[node], place, TurnOf(world[node]));
        }

        int[] above =
        [
            .. Enumerable
                .Range(0, count)
                .Where(node => isBone[node] && nearest[node] < 0)
                .Select(node => parents[node])
                .Distinct(),
        ];
        string armature = PolygonModel.CleanName(above is [>= 0] ? model.Nodes[above[0]].Name : null, PolygonSkin.UsualArmature);
        return new ModelBones(made, armature, numberOf, nearest, order, parents);
    }

    /// <summary>The nodes that have a joint somewhere under them.</summary>
    private static bool[] Carriers(Model model, bool[] isJoint)
    {
        bool[] carries = new bool[isJoint.Length];
        for (int node = 0; node < isJoint.Length; node++)
        {
            if (!isJoint[node])
                continue;
            for (int at = model.Nodes[node].Parent; (uint)at < (uint)carries.Length && !carries[at]; at = model.Nodes[at].Parent)
                carries[at] = true;
        }

        return carries;
    }

    /// <summary>All nodes, each after its parent; a parent that is none, or closes a loop, is -1 as in <see cref="EditTools.RestWorld"/>.</summary>
    private static int[] ParentsFirst(Model model, out int[] parents)
    {
        int count = model.Nodes.Count;
        parents = new int[count];
        int[] order = new int[count];
        byte[] state = new byte[count];
        var chain = new Stack<int>();
        int done = 0;
        for (int i = 0; i < count; i++)
        {
            for (int at = i; (uint)at < (uint)count && state[at] == 0; at = model.Nodes[at].Parent)
            {
                state[at] = 1;
                chain.Push(at);
            }

            while (chain.TryPop(out int node))
            {
                int parent = model.Nodes[node].Parent;
                parents[node] = (uint)parent < (uint)count && state[parent] == 2 ? parent : -1;
                state[node] = 2;
                order[done++] = node;
            }
        }

        return order;
    }

    /// <summary>
    /// The turn that takes a node's own axes to where they point in the mesh's space. Its own Y, along which most programs lay a bone, goes just where the matrix
    /// takes it, Z as near as a turn can, and X where they leave it: so a mirrored node has a turn too.
    /// </summary>
    public static Quaternion TurnOf(Matrix4x4 world)
    {
        Vector3 y = Unit(PolygonMesh.ZUp(new Vector3(world.M21, world.M22, world.M23)), Vector3.UnitY);
        Vector3 z = PolygonMesh.ZUp(new Vector3(world.M31, world.M32, world.M33));
        z = Unit(z, default);
        z = Unit(
            z - (y * Vector3.Dot(y, z)),
            Unit(Vector3.Cross(MathF.Abs(y.X) < 0.9f ? Vector3.UnitX : Vector3.UnitZ, y), default)
        );
        Vector3 x = Vector3.Cross(y, z);
        var turn = Quaternion.CreateFromRotationMatrix(
            new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1)
        );
        return Quaternion.Normalize(turn);
    }

    /// <summary>The direction of a vector, however short; <paramref name="other"/> when it has none.</summary>
    private static Vector3 Unit(Vector3 vector, Vector3 other)
    {
        Vector3 size = Vector3.Abs(vector);
        float largest = MathF.Max(size.X, MathF.Max(size.Y, size.Z));
        return largest > 0 && float.IsFinite(largest) ? EditTools.SafeNormalize(vector / largest, other) : other;
    }
}
