using System.Numerics;
using Darkraise.Models;
using Darkraise.Models.Inspection;

namespace Darkraise.Tests.Models.Inspection;

/// <summary>A mesh put together from boxes, open to changes so that a test can plant one fault.</summary>
internal sealed class BoxMesh
{
    public List<Vector3> Points { get; } = [];

    public List<Vector4> Colours { get; } = [];

    /// <summary>Empty for a mesh that stores none.</summary>
    public List<Vector3> Normals { get; } = [];

    public List<Vector2> Coordinates { get; } = [];

    public List<JointInfluences> Influences { get; } = [];

    public List<uint> Indices { get; } = [];

    /// <summary>
    /// Adds a closed box: six sides of four points and two triangles, in the order +X, -X, +Y, -Y, +Z, -Z. Each side has
    /// its own sixth of the strip that belongs to the box on the texture.
    /// </summary>
    public BoxMesh Box(Vector3 low, Vector3 high, int bone = 0, int strip = 0, int strips = 1)
    {
        Vector3 middle = (low + high) / 2;
        Vector3 half = (high - low) / 2;
        (Vector3 N, Vector3 U, Vector3 V)[] sides =
        [
            (Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ),
            (-Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY),
            (Vector3.UnitY, Vector3.UnitZ, Vector3.UnitX),
            (-Vector3.UnitY, Vector3.UnitX, Vector3.UnitZ),
            (Vector3.UnitZ, Vector3.UnitX, Vector3.UnitY),
            (-Vector3.UnitZ, Vector3.UnitY, Vector3.UnitX),
        ];
        for (int side = 0; side < sides.Length; side++)
        {
            (Vector3 n, Vector3 u, Vector3 v) = sides[side];
            uint first = (uint)Points.Count;
            foreach ((int s, int t) in new[] { (0, 0), (1, 0), (1, 1), (0, 1) })
            {
                Points.Add(middle + (half * (n + (u * ((2 * s) - 1)) + (v * ((2 * t) - 1)))));
                Colours.Add(Vector4.One);
                Coordinates.Add(new Vector2((side + s) / 6f, (strip + t) / (float)strips));
                Influences.Add(new JointInfluences((ushort)bone, 0, 0, 0, Vector4.UnitX));
            }

            Indices.AddRange([first, first + 1, first + 2, first, first + 2, first + 3]);
        }

        return this;
    }

    /// <summary>Gives the four points of one side of the last box a colour, linear.</summary>
    public BoxMesh Paint(int side, Vector4 colour)
    {
        for (int i = 0; i < 4; i++)
            Colours[Colours.Count - 24 + (side * 4) + i] = colour;
        return this;
    }

    /// <summary>Turns a run of triangles to look the other way.</summary>
    public BoxMesh Turn(int firstTriangle, int count)
    {
        for (int t = firstTriangle; t < firstTriangle + count; t++)
            (Indices[(t * 3) + 1], Indices[(t * 3) + 2]) = (Indices[(t * 3) + 2], Indices[(t * 3) + 1]);
        return this;
    }

    public ModelMesh Build(bool isSkinned = false, bool hasCoordinates = true) =>
        new()
        {
            Primitives =
            [
                new MeshPrimitive
                {
                    Positions = Points.ToArray(),
                    Normals = Normals.ToArray(),
                    Colors = Colours.ToArray(),
                    TexCoords = hasCoordinates ? [Coordinates.ToArray()] : [],
                    Influences = isSkinned ? Influences.ToArray() : default,
                    Indices = Indices.ToArray(),
                    Material = 0,
                },
            ],
        };

    /// <summary>The mesh on one node, with a material that has a texture without a picture.</summary>
    public Model Alone(Matrix4x4? place = null, bool hasCoordinates = true) =>
        new()
        {
            Meshes = [Build(hasCoordinates: hasCoordinates)],
            Nodes =
            [
                new ModelNode
                {
                    Name = "thing",
                    Mesh = 0,
                    LocalTransform = place ?? Matrix4x4.Identity,
                },
            ],
            Materials = [new ModelMaterial { BaseColorTexture = new TextureSlot(0, 0) }],
            Textures = [new ModelTexture(null, TextureSampler.Default)],
        };
}

/// <summary>Figures with bones and clips, made in code.</summary>
internal static class Figures
{
    public const float Height = 1.6f;

    /// <summary>
    /// A body and two feet of boxes, 1.6 high, on a skeleton whose top node is no joint. It walks in its place, a step
    /// in half a second: the standing foot goes back at 1 metre a second times <paramref name="pace"/>, the other one
    /// swings forwards, 10 cm high in the middle.
    /// </summary>
    /// <param name="pace">The speed of the feet.</param>
    /// <param name="hung">How far the feet hang over the ground during the whole clip.</param>
    /// <param name="carried">How far the clip carries the figure along in its one second.</param>
    /// <param name="wrong">A point of the left foot that hangs on the body instead, or -1.</param>
    public static Model Walker(float pace = 1, float hung = 0, float carried = 0, int wrong = -1)
    {
        BoxMesh mesh = new BoxMesh()
            .Box(new Vector3(-0.2f, 0.4f, -0.1f), new Vector3(0.2f, Height, 0.1f), 0, 0, 3)
            .Box(new Vector3(0.05f, 0, -0.05f), new Vector3(0.15f, 0.1f, 0.15f), 1, 1, 3)
            .Box(new Vector3(-0.15f, 0, -0.05f), new Vector3(-0.05f, 0.1f, 0.15f), 2, 2, 3);
        if (wrong >= 0)
            mesh.Influences[24 + wrong] = new JointInfluences(0, 0, 0, 0, Vector4.UnitX);
        float z = 0.25f * pace;
        float up = 0.05f + hung;
        ModelNode[] nodes =
        [
            Bone("skeleton", -1, Vector3.Zero, 1, 2, 3, 4),
            Bone("hips", 0, new Vector3(0, 0.8f, 0)),
            Bone("foot.L", 0, new Vector3(0.1f, 0.05f, 0)),
            Bone("foot.R", 0, new Vector3(-0.1f, 0.05f, 0)),
            new ModelNode
            {
                Name = "body",
                Parent = 0,
                Mesh = 0,
                Skin = 0,
            },
        ];
        return new Model
        {
            Nodes = nodes,
            SceneRoots = [0],
            Meshes = [mesh.Build(isSkinned: true)],
            Materials = [new ModelMaterial()],
            Skins =
            [
                new ModelSkin
                {
                    Joints = [1, 2, 3],
                    InverseBindMatrices =
                    [
                        .. nodes[1..4].Select(node => Matrix4x4.CreateTranslation(-node.LocalTransform.Translation)),
                    ],
                },
            ],
            Animations =
            [
                new ModelAnimation
                {
                    Name = "walk",
                    Channels =
                    [
                        Way(0, [0, 1], [Vector3.Zero, new Vector3(0, 0, carried)]),
                        Way(
                            2,
                            [0, 0.5f, 0.75f, 1],
                            [new(0.1f, up, z), new(0.1f, up, -z), new(0.1f, up + 0.1f, 0), new(0.1f, up, z)]
                        ),
                        Way(
                            3,
                            [0, 0.25f, 0.5f, 1],
                            [new(-0.1f, up, -z), new(-0.1f, up + 0.1f, 0), new(-0.1f, up, z), new(-0.1f, up, -z)]
                        ),
                    ],
                },
            ],
        };
    }

    /// <summary>The model on one more node, with a channel for its place that never changes, as exporters write it.</summary>
    public static Model UnderAStillTop(Model model)
    {
        int top = model.Nodes.Count;
        ModelNode old = model.Nodes[0];
        return new Model
        {
            Nodes =
            [
                new ModelNode
                {
                    Name = old.Name,
                    Parent = top,
                    Children = old.Children,
                    LocalTransform = old.LocalTransform,
                    Rest = old.Rest,
                },
                .. model.Nodes.Skip(1),
                Bone("top", -1, Vector3.Zero, 0),
            ],
            SceneRoots = [top],
            Meshes = model.Meshes,
            Materials = model.Materials,
            Skins = model.Skins,
            Animations =
            [
                new ModelAnimation
                {
                    Name = model.Animations[0].Name,
                    Channels = [Way(top, [0, 1], [Vector3.Zero, Vector3.Zero]), .. model.Animations[0].Channels],
                },
            ],
        };
    }

    /// <summary>
    /// A thing that swells by a fifth and goes back, or one whose second shape comes and goes, once in 32 frames of a 32nd
    /// of a second, with keys for the frames named. Its first shape stays at a half.
    /// </summary>
    public static Model Swelling(AnimationPath path, int keys = 33)
    {
        var values = new List<float>();
        for (int k = 0; k < keys; k++)
        {
            float wave = 0.2f * (float)Math.Sin(k * Math.PI / 16);
            values.AddRange(path == AnimationPath.Scale ? [1 + wave, 1, 1 + wave] : [0.5f, 0.5f + wave]);
        }

        return new Model
        {
            Meshes = [new ModelMesh { Primitives = [new MeshPrimitive { Targets = [new MorphTarget(), new MorphTarget()] }] }],
            Nodes = [new ModelNode { Name = "drop", Mesh = 0 }],
            Animations =
            [
                new ModelAnimation
                {
                    Name = "swell",
                    Channels =
                    [
                        new AnimationChannel
                        {
                            Path = path,
                            Times = Enumerable.Range(0, keys).Select(k => k / 32f).ToArray(),
                            Values = values.ToArray(),
                        },
                    ],
                },
            ],
        };
    }

    /// <summary>When the feet of <see cref="Walker"/> stand, told truly. The right one is told over the seam.</summary>
    public static FootContact[] Contacts { get; } = [new("foot.L", 0, 0.5), new("foot.R", 0.5, 0)];

    /// <summary>
    /// One bone that swings about X, 30 degrees each way, once in 32 frames of a 32nd of a second, with keys for the
    /// frames named.
    /// </summary>
    public static Model Swing(int keys = 33, float startsAt = 0, bool isClosedByCopy = false, bool isStill = false)
    {
        var times = new List<float>();
        var values = new List<float>();
        for (int k = 0; k < keys; k++)
            Add(k, isStill ? 0 : k);
        if (isClosedByCopy)
            Add(keys, 0);
        return new Model
        {
            Nodes = [Bone("arm", -1, Vector3.Zero)],
            Animations =
            [
                new ModelAnimation
                {
                    Name = "swing",
                    Channels =
                    [
                        new AnimationChannel
                        {
                            Path = AnimationPath.Rotation,
                            Times = times.ToArray(),
                            Values = values.ToArray(),
                        },
                    ],
                },
            ],
        };

        void Add(int at, int shows)
        {
            times.Add(startsAt + (at / 32f));
            Quaternion turn = Turn(30 * Math.Sin(shows * Math.PI / 16));
            values.AddRange([turn.X, turn.Y, turn.Z, turn.W]);
        }
    }

    /// <summary>The same model with a clip whose first channel has other values.</summary>
    public static Model WithValues(Model model, Action<float[]> change)
    {
        AnimationChannel old = model.Animations[0].Channels[0];
        float[] values = old.Values.ToArray();
        change(values);
        return new Model
        {
            Nodes = model.Nodes,
            Animations =
            [
                new ModelAnimation
                {
                    Name = model.Animations[0].Name,
                    Channels =
                    [
                        new AnimationChannel
                        {
                            Node = old.Node,
                            Path = old.Path,
                            Interpolation = old.Interpolation,
                            Times = old.Times,
                            Values = values,
                        },
                    ],
                },
            ],
        };
    }

    public static Quaternion Turn(double degrees) =>
        Quaternion.CreateFromAxisAngle(Vector3.UnitX, (float)(degrees * Math.PI / 180));

    private static ModelNode Bone(string name, int parent, Vector3 at, params int[] children) =>
        new()
        {
            Name = name,
            Parent = parent,
            Children = children,
            LocalTransform = Matrix4x4.CreateTranslation(at),
            Rest = new NodeTransform(at, Quaternion.Identity, Vector3.One),
        };

    private static AnimationChannel Way(int node, float[] times, Vector3[] places) =>
        new()
        {
            Node = node,
            Path = AnimationPath.Translation,
            Times = times,
            Values = places.SelectMany(place => new[] { place.X, place.Y, place.Z }).ToArray(),
        };
}
