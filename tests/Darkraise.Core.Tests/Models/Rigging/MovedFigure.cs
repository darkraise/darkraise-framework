using System.Numerics;
using Darkraise.Models;

namespace Darkraise.Tests.Models.Rigging;

/// <summary>
/// A figure of round columns, tubes and balls on two bones, one that stands still and one that swings to the front and
/// back again within a second. Measured in dots as a picture is; a dot is a hundredth of a metre and the ground is row 200.
/// </summary>
internal sealed class MovedFigure
{
    public const double MetresPerDot = 0.01;
    private const int Columns = 24;

    /// <summary>The number of a point's bone.</summary>
    public const int Still = 0;

    /// <summary>The number of the bone that swings.</summary>
    public const int Swinging = 1;

    private readonly List<(string Name, Vector3[] Positions, uint[] Indices, JointInfluences[] Influences)> _parts = [];

    /// <summary>Where the swinging bone turns.</summary>
    public (double X, double Y, double Row) Pivot { get; init; } = (0, 0, 100);

    /// <summary>How far it swings, in degrees; its lower end goes to the front.</summary>
    public double Swing { get; init; }

    /// <summary>How far the whole figure is lifted in the middle of the clip, in dots.</summary>
    public double Lift { get; init; }

    /// <summary>The time of the clip's first key, in seconds.</summary>
    public float Start { get; init; }

    /// <summary>Whether the clip ends where it is farthest out, after half a second.</summary>
    public bool EndsFarOut { get; init; }

    /// <summary>A closed upright column.</summary>
    public MovedFigure Column(string name, int bone, double x, double y, double radius, double top, double bottom) =>
        Turned(name, bone, x, y, [(0, top), .. Side(radius, top, bottom), (0, bottom)], isRing: false);

    /// <summary>A closed upright tube with a wall.</summary>
    public MovedFigure Tube(string name, int bone, double inner, double outer, double top, double bottom) =>
        Turned(name, bone, 0, 0, [.. Side(outer, top, bottom), .. Side(inner, top, bottom).Reverse()], isRing: true);

    public MovedFigure Ball(string name, int bone, double x, double y, double row, double radius) =>
        Turned(
            name,
            bone,
            x,
            y,
            [
                .. Enumerable
                    .Range(0, 13)
                    .Select(i => Math.PI * i / 12)
                    .Select(down => (i: down, sin: Math.Sin(down)))
                    .Select(at => (at.sin < 1e-9 ? 0 : radius * at.sin, row - (radius * Math.Cos(at.i)))),
            ],
            isRing: false
        );

    /// <summary>Gives the point of the last part nearest to a place to another bone.</summary>
    public MovedFigure LeaveBehind(double x, double y, double row)
    {
        (_, Vector3[] positions, _, JointInfluences[] influences) = _parts[^1];
        int nearest = Enumerable.Range(0, positions.Length).MinBy(i => Vector3.Distance(positions[i], Place(x, y, row)));
        influences[nearest] = Held(influences[nearest].Joint0 == Still ? Swinging : Still);
        return this;
    }

    /// <summary>The model with a node for every part.</summary>
    public Model Build() => Build([.. _parts.Select((part, i) => (part.Name, new[] { i }))]);

    /// <summary>The model with a node for every name, each a mesh of several parts that are told by their numbers.</summary>
    public Model Build(params (string Name, int[] Parts)[] nodes)
    {
        int bones = nodes.Length;
        Vector3 pivot = Place(Pivot.X, Pivot.Y, Pivot.Row);
        return new Model
        {
            SceneRoots = [.. Enumerable.Range(0, bones + 1)],
            Nodes =
            [
                .. nodes.Select(
                    (node, n) =>
                        new ModelNode
                        {
                            Name = node.Name,
                            Mesh = n,
                            Skin = 0,
                        }
                ),
                new ModelNode
                {
                    Name = "still",
                    Children = [bones + 1],
                    Rest = NodeTransform.Identity,
                },
                new ModelNode
                {
                    Name = "swinging",
                    Parent = bones,
                    Rest = NodeTransform.Identity with { Translation = pivot },
                    LocalTransform = Matrix4x4.CreateTranslation(pivot),
                },
            ],
            Meshes = [.. nodes.Select(node => new ModelMesh { Primitives = [.. node.Parts.Select(Primitive)] })],
            Skins =
            [
                new ModelSkin
                {
                    Joints = [bones, bones + 1],
                    InverseBindMatrices = [Matrix4x4.Identity, Matrix4x4.CreateTranslation(-pivot)],
                },
            ],
            Animations = [new ModelAnimation { Name = "swing", Channels = [Lifted(bones), Swung(bones + 1)] }],
        };
    }

    private MeshPrimitive Primitive(int part) =>
        new()
        {
            Positions = _parts[part].Positions,
            Indices = _parts[part].Indices,
            Influences = _parts[part].Influences,
        };

    private AnimationChannel Lifted(int node) =>
        new()
        {
            Node = node,
            Path = AnimationPath.Translation,
            Interpolation = AnimationInterpolation.Linear,
            Times = Times,
            Values = new float[] { 0, 0, 0, 0, (float)(Lift * MetresPerDot), 0, 0, 0, 0 }.AsMemory(0, Times.Length * 3),
        };

    private AnimationChannel Swung(int node)
    {
        // Turned about the axis to the figure's left, what hangs below goes to the front, which is +Z.
        var turned = Quaternion.CreateFromAxisAngle(Vector3.UnitX, (float)(-Swing * Math.PI / 180));
        return new AnimationChannel
        {
            Node = node,
            Path = AnimationPath.Rotation,
            Interpolation = AnimationInterpolation.Linear,
            Times = Times,
            Values = new float[] { 0, 0, 0, 1, turned.X, turned.Y, turned.Z, turned.W, 0, 0, 0, 1 }.AsMemory(0, Times.Length * 4),
        };
    }

    private float[] Times => EndsFarOut ? [Start, Start + 0.5f] : [Start, Start + 0.5f, Start + 1];

    private static IEnumerable<(double Radius, double Row)> Side(double radius, double top, double bottom)
    {
        int steps = (int)Math.Ceiling((bottom - top) / 2);
        for (int i = 0; i <= steps; i++)
            yield return (radius, top + ((bottom - top) * i / steps));
    }

    /// <summary>An outline turned round an upright axis: outside from top to bottom, and for a ring the inside back up.</summary>
    private MovedFigure Turned(string name, int bone, double x, double y, (double Radius, double Row)[] outline, bool isRing)
    {
        var positions = new List<Vector3>();
        var first = new int[outline.Length];
        for (int i = 0; i < outline.Length; i++)
        {
            first[i] = positions.Count;
            int points = outline[i].Radius == 0 ? 1 : Columns;
            for (int column = 0; column < points; column++)
            {
                (double sin, double cos) = Math.SinCos(Math.Tau * column / Columns);
                positions.Add(Place(x + (outline[i].Radius * cos), y + (outline[i].Radius * sin), outline[i].Row));
            }
        }

        var indices = new List<uint>();
        for (int i = 0; i < (isRing ? outline.Length : outline.Length - 1); i++)
        {
            int below = (i + 1) % outline.Length;
            for (int column = 0; column < Columns; column++)
            {
                (uint a, uint b) = (Point(i, column), Point(i, column + 1));
                (uint c, uint d) = (Point(below, column), Point(below, column + 1));
                if (a != b)
                    indices.AddRange([a, d, b]);
                if (c != d)
                    indices.AddRange([a, c, d]);
            }
        }

        _parts.Add((name, [.. positions], [.. indices], [.. Enumerable.Repeat(Held(bone), positions.Count)]));
        return this;

        uint Point(int ring, int column) => (uint)(first[ring] + (outline[ring].Radius == 0 ? 0 : column % Columns));
    }

    private static JointInfluences Held(int bone) => new((ushort)bone, 0, 0, 0, new Vector4(1, 0, 0, 0));

    private static Vector3 Place(double x, double y, double row) =>
        new((float)(x * MetresPerDot), (float)((200 - row) * MetresPerDot), (float)(-y * MetresPerDot));
}
