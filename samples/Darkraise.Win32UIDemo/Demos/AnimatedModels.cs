namespace Darkraise.Win32UIDemo.Demos;

using System.Numerics;
using Darkraise.Models;

/// <summary>
/// A skinned tentacle standing on the floor: a tapered tube bent by a chain of joints, with clips that sway and curl it.
/// The worst case has 64 joints and 40 clips with long names, one of no length and one an hour long.
/// </summary>
internal static class AnimatedModels
{
    private const float Height = 4f;
    private const int Slices = 16;
    private const int RingsPerJoint = 4;
    private const float KeyStep = 0.125f;

    public static Model Tentacle() => Build(8, [Sway("Sway", 2f, 0.35f), Curl("Curl", 3f)]);

    /// <summary>The tentacle with a morph target, "Bulge", that swells its middle.</summary>
    public static Model Morphing() => Build(8, [Sway("Sway", 2f, 0.35f)], bulge: true);

    public static Model WorstCase()
    {
        var clips = new List<ModelAnimation>();
        for (int i = 0; i < 40; i++)
        {
            string name = $"A clip with a long name that keeps going past the box, number {i + 1:00}";
            clips.Add(
                i switch
                {
                    0 => Still(name),
                    1 => Hour(name),
                    _ => i % 2 == 0 ? Sway(name, 1f + (i * 0.05f), 0.08f) : Curl(name, 1.5f + (i * 0.05f)),
                }
            );
        }

        return Build(64, clips);
    }

    private static Model Build(int joints, List<ModelAnimation> clips, bool bulge = false)
    {
        float step = Height / joints;
        var nodes = new List<ModelNode>();
        for (int i = 0; i < joints; i++)
        {
            Vector3 offset = i == 0 ? Vector3.Zero : new Vector3(0, step, 0);
            nodes.Add(
                new ModelNode
                {
                    Name = joints > 8 ? null : $"Joint {i + 1}",
                    Parent = i - 1,
                    Children = i + 1 < joints ? [i + 1] : [],
                    LocalTransform = Matrix4x4.CreateTranslation(offset),
                    Rest = NodeTransform.Identity with { Translation = offset },
                }
            );
        }

        nodes.Add(
            new ModelNode
            {
                Name = joints > 8 ? null : "Tentacle",
                Mesh = 0,
                Skin = 0,
            }
        );
        return new Model
        {
            Nodes = nodes,
            SceneRoots = [0, joints],
            Meshes =
            [
                new ModelMesh
                {
                    Name = joints > 8 ? null : "Tentacle",
                    Primitives = [Tube(joints, step, bulge)],
                    TargetNames = bulge ? ["Bulge"] : [],
                },
            ],
            Materials =
            [
                new ModelMaterial
                {
                    Name = "Skin",
                    BaseColorFactor = new Vector4(0.2f, 0.62f, 0.58f, 1),
                    MetallicFactor = 0,
                    RoughnessFactor = 0.5f,
                },
            ],
            Skins =
            [
                new ModelSkin
                {
                    Joints = [.. Enumerable.Range(0, joints)],
                    InverseBindMatrices =
                    [
                        .. Enumerable.Range(0, joints).Select(i => Matrix4x4.CreateTranslation(0, -i * step, 0)),
                    ],
                },
            ],
            Animations = clips,
        };
    }

    // A tapered tube from the floor to the top, each ring weighted between the two joints around it.
    private static MeshPrimitive Tube(int joints, float step, bool bulge = false)
    {
        int rings = joints * RingsPerJoint;
        var positions = new List<Vector3>();
        var normals = new List<Vector3>();
        var influences = new List<JointInfluences>();
        var swell = new List<Vector3>();
        for (int ring = 0; ring <= rings; ring++)
        {
            float y = Height * ring / rings;
            float radius = 0.35f - (0.25f * ring / rings);
            float at = Math.Min(y / step, joints - 1);
            int lower = (int)MathF.Floor(at);
            int upper = Math.Min(lower + 1, joints - 1);
            float weight = upper == lower ? 0 : at - lower;
            for (int slice = 0; slice <= Slices; slice++)
            {
                float angle = slice * 2 * MathF.PI / Slices;
                var normal = new Vector3(MathF.Sin(angle), 0, MathF.Cos(angle));
                positions.Add((normal * radius) + new Vector3(0, y, 0));
                normals.Add(normal);
                float fromMiddle = ((y / Height) - 0.5f) / 0.18f;
                swell.Add(normal * (0.3f * MathF.Exp(-fromMiddle * fromMiddle)));
                influences.Add(new JointInfluences((ushort)lower, (ushort)upper, 0, 0, new Vector4(1 - weight, weight, 0, 0)));
            }
        }

        var indices = new List<uint>();
        for (int ring = 0; ring < rings; ring++)
        {
            for (int slice = 0; slice < Slices; slice++)
            {
                uint a = (uint)((ring * (Slices + 1)) + slice);
                uint b = a + 1;
                uint c = a + Slices + 1;
                uint d = c + 1;
                indices.AddRange([a, b, c, b, d, c]);
            }
        }

        return new MeshPrimitive
        {
            Positions = positions.ToArray(),
            Normals = normals.ToArray(),
            Indices = indices.ToArray(),
            Influences = influences.ToArray(),
            Targets = bulge ? [new MorphTarget { PositionDeltas = swell.ToArray() }] : [],
            Material = 0,
        };
    }

    // Every joint rocks about Z, each a little behind the one below it.
    private static ModelAnimation Sway(string name, float duration, float amplitude) =>
        Rotations(
            name,
            duration,
            (joint, t) =>
                Quaternion.CreateFromAxisAngle(
                    Vector3.UnitZ,
                    amplitude * MathF.Sin((2 * MathF.PI * t / duration) - (joint * 0.6f))
                )
        );

    // The tentacle curls forward about X and back, more towards the top.
    private static ModelAnimation Curl(string name, float duration) =>
        Rotations(
            name,
            duration,
            (joint, t) =>
                Quaternion.CreateFromAxisAngle(
                    Vector3.UnitX,
                    0.25f * (1 - MathF.Cos(2 * MathF.PI * t / duration)) * MathF.Min(1, joint / 3f)
                )
        );

    private static ModelAnimation Rotations(string name, float duration, Func<int, float, Quaternion> at)
    {
        int keys = (int)MathF.Ceiling(duration / KeyStep) + 1;
        float[] times = [.. Enumerable.Range(0, keys).Select(key => Math.Min(key * KeyStep, duration))];
        // The 64-joint worst case moves the first eight joints, so its clips stay small.
        var channels = new List<AnimationChannel>();
        for (int joint = 0; joint < 8; joint++)
        {
            var values = new float[keys * 4];
            for (int key = 0; key < keys; key++)
            {
                Quaternion rotation = at(joint, times[key]);
                values[key * 4] = rotation.X;
                values[(key * 4) + 1] = rotation.Y;
                values[(key * 4) + 2] = rotation.Z;
                values[(key * 4) + 3] = rotation.W;
            }

            channels.Add(
                new AnimationChannel
                {
                    Node = joint,
                    Path = AnimationPath.Rotation,
                    Interpolation = AnimationInterpolation.Linear,
                    Times = times,
                    Values = values,
                }
            );
        }

        return new ModelAnimation { Name = name, Channels = channels };
    }

    private static ModelAnimation Still(string name) =>
        new()
        {
            Name = name,
            Channels =
            [
                new AnimationChannel
                {
                    Node = 0,
                    Path = AnimationPath.Rotation,
                    Times = new float[] { 0 },
                    Values = new float[] { 0, 0, 0.17f, 0.985f },
                },
            ],
        };

    private static ModelAnimation Hour(string name) =>
        new()
        {
            Name = name,
            Channels =
            [
                new AnimationChannel
                {
                    Node = 0,
                    Path = AnimationPath.Rotation,
                    Interpolation = AnimationInterpolation.Linear,
                    Times = new float[] { 0, 3600 },
                    Values = new float[] { 0, 0, 0, 1, 0, 0, 0.2955f, 0.9553f },
                },
            ],
        };
}
