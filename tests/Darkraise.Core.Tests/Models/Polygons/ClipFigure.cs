using System.Numerics;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Gltf;
using Darkraise.Models.Polygons;

namespace Darkraise.Tests.Models.Polygons;

/// <summary>
/// A made-up leg with clips, as a model from outside has them: centimetres, below a node that is turned and scaled. Its bones are
/// hip, knee and toe; the toe has no key.
/// </summary>
internal static class ClipFigure
{
    public const int Rig = 1;
    public const int Hip = 2;
    public const int Knee = 3;
    public const int Toe = 4;

    public static readonly Matrix4x4 Above =
        Matrix4x4.CreateScale(0.01f) * Matrix4x4.CreateRotationX(-MathF.PI / 2) * Matrix4x4.CreateTranslation(0.1f, 0.2f, 0);

    /// <summary>The model with some clips.</summary>
    public static Model Model(params ModelAnimation[] clips)
    {
        NodeTransform[] rests =
        [
            NodeTransform.Identity,
            new(new(0.1f, 0.2f, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2), new(0.01f)),
            new(new(3, 0, 90), Turned(20, 5, 0), Vector3.One),
            new(new(0, 40, 2), Turned(-15, 0, 30), Vector3.One),
            new(new(0, 38, 0), Turned(60, 0, 0), Vector3.One),
        ];
        Matrix4x4[] world = [.. rests.Select(rest => rest.ToMatrix())];
        for (int node = Hip; node <= Toe; node++)
            world[node] *= world[node - 1];
        Vector3[] points = [.. Enumerable.Range(Hip, 3).SelectMany(node => Corners(world[node].Translation))];
        return new Model
        {
            Nodes =
            [
                Node("leg", -1, rests[0], [], mesh: 0),
                Node("Rig", -1, rests[1], [Hip]),
                Node("hip", Rig, rests[2], [Knee]),
                Node("knee", Hip, rests[3], [Toe]),
                Node("toe", Knee, rests[4], []),
            ],
            SceneRoots = [0, Rig],
            Meshes =
            [
                new ModelMesh
                {
                    Primitives =
                    [
                        new MeshPrimitive
                        {
                            Positions = points,
                            Indices = new uint[] { 0, 1, 2, 3, 4, 5, 6, 7, 8 },
                            Influences = (JointInfluences[])
                                [
                                    .. Enumerable
                                        .Range(0, 9)
                                        .Select(v => new JointInfluences((ushort)(v / 3), 0, 0, 0, Vector4.UnitX)),
                                ],
                        },
                    ],
                },
            ],
            Skins =
            [
                new ModelSkin
                {
                    Joints = [Hip, Knee, Toe],
                    InverseBindMatrices =
                    [
                        .. Enumerable
                            .Range(Hip, 3)
                            .Select(node => Matrix4x4.Invert(world[node], out Matrix4x4 back) ? back : default),
                    ],
                },
            ],
            Animations = clips,
        };

        static Vector3[] Corners(Vector3 at) => [at, at + new Vector3(0.05f, 0, 0), at + new Vector3(0, 0, 0.05f)];

        static ModelNode Node(string name, int parent, NodeTransform rest, int[] children, int? mesh = null) =>
            new()
            {
                Name = name,
                Parent = parent,
                Children = children,
                LocalTransform = rest.ToMatrix(),
                Rest = rest,
                Mesh = mesh,
                Skin = mesh,
            };
    }

    /// <summary>A step: the hip goes up and down and turns, the knee bends.</summary>
    public static ModelAnimation Step(string? name = "step", int frames = 13, float rate = 24, float late = 0)
    {
        float[] times = [.. Enumerable.Range(0, frames).Select(frame => late + (frame / rate))];
        return new ModelAnimation
        {
            Name = name,
            Channels =
            [
                Places(Hip, times, t => new(3 + (5 * MathF.Sin(4 * t)), 2 * t, 90 + (4 * MathF.Cos(9 * t)))),
                Turns(Hip, times, t => Turned(20 + (30 * t), 5, 40 * MathF.Sin(3 * t))),
                Turns(Knee, times, t => Turned(-15 - (100 * t), 0, 30)),
            ],
        };
    }

    public static AnimationChannel Places(
        int node,
        float[] times,
        Func<float, Vector3> at,
        AnimationPath path = AnimationPath.Translation,
        AnimationInterpolation kind = AnimationInterpolation.Linear
    ) =>
        new()
        {
            Node = node,
            Path = path,
            Interpolation = kind,
            Times = times,
            Values = (float[])[.. times.Select(at).SelectMany(v => new[] { v.X, v.Y, v.Z })],
        };

    public static AnimationChannel Turns(
        int node,
        float[] times,
        Func<float, Quaternion> at,
        AnimationInterpolation kind = AnimationInterpolation.Linear
    ) =>
        new()
        {
            Node = node,
            Path = AnimationPath.Rotation,
            Interpolation = kind,
            Times = times,
            Values = (float[])[.. times.Select(at).SelectMany(q => new[] { q.X, q.Y, q.Z, q.W })],
        };

    public static Quaternion Turned(float x, float y, float z) =>
        Quaternion.CreateFromYawPitchRoll(float.DegreesToRadians(y), float.DegreesToRadians(x), float.DegreesToRadians(z));

    public static PolygonMesh Open(Model model, params string[] clips) =>
        PolygonModel.Open(model, "leg", null, new PolygonModelOptions { Clips = clips });

    /// <summary>The model once written as a GLB and read again.</summary>
    public static Model ThroughGlb(Model model)
    {
        using var file = new MemoryStream();
        GlbWriter.Write(model, file);
        return ModelReaderRegistry.CreateDefault().Read(ByteSource.FromMemory(file.ToArray()));
    }

    /// <summary>
    /// The farthest that a bone, or a place 10 cm beside it along each of its axes, is from where <see cref="ModelPose"/> has it, over
    /// all frames; the first is at <paramref name="from"/> seconds of the model's clip.
    /// </summary>
    public static double Off(PolygonMesh mesh, int clip, Model model, int animation, double from = 0)
    {
        PolygonClip own = mesh.Clips[clip];
        var frames = new ClipFrames(mesh.Skin!, own);
        int count = model.Nodes.Count;
        (var local, var rest, var world) = (new Matrix4x4[count], new Matrix4x4[count], new Matrix4x4[count]);
        ModelPose.Sample(model, null, 0, local);
        ModelPose.World(model, local, rest);
        double farthest = 0;
        for (int frame = 0; frame < own.Frames; frame++)
        {
            ModelPose.Sample(model, model.Animations[animation], (float)(from + (frame / own.Rate)), local);
            ModelPose.World(model, local, world);
            frames.Take(frame);
            for (int bone = 0; bone < mesh.Skin!.Bones.Count; bone++)
            {
                int node = model.Nodes.ToList().FindIndex(one => one.Name == mesh.Skin.Bones[bone].Name);
                Assert.True(Matrix4x4.Invert(rest[node], out Matrix4x4 back));
                Vector3 joint = rest[node].Translation;
                foreach (Vector3 beside in (Vector3[])[default, new(0.1f, 0, 0), new(0, 0.1f, 0), new(0, 0, 0.1f)])
                {
                    Vector3 there = Vector3.Transform(Vector3.Transform(joint + beside, back), world[node]);
                    Double3 here = frames.Moved(bone, new Double3(PolygonMesh.ZUp(joint + beside)));
                    farthest = Math.Max(farthest, (here - new Double3(PolygonMesh.ZUp(there))).Length());
                }
            }
        }

        return farthest;
    }
}

/// <summary>A list that asks for a stop once it is looked through, or looked through for the given time.</summary>
internal sealed class Stopping<T>(IReadOnlyList<T> items, CancellationTokenSource stop, int time = 1) : IReadOnlyList<T>
{
    public T this[int index] => items[index];

    public int Count => items.Count;

    public int Looks { get; private set; }

    public IEnumerator<T> GetEnumerator()
    {
        if (++Looks == time)
            stop.Cancel();
        return items.GetEnumerator();
    }

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
