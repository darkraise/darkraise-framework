using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Models;
using static Darkraise.Tests.Models.GltfTestFiles;

namespace Darkraise.Tests.Models;

public sealed class GltfSkinTests
{
    private static readonly float[] Identity = [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1];

    private static byte[] File(byte[] buffer, string attributes, string accessors, string views, string more = "") =>
        Json(
            $$"""
            {
              "asset": { "version": "2.0" },
              "scenes": [ { "nodes": [ 0, 1 ] } ],
              "nodes": [
                { "mesh": 0, "skin": 0 },
                { "name": "hip", "translation": [ 0, 1, 0 ], "children": [ 2 ] },
                { "name": "knee", "rotation": [ 0, 0, 0.70710677, 0.70710677 ], "scale": [ 1, 2, 1 ] }
              ],
              "meshes": [ { "primitives": [ { "attributes": { {{attributes}} } } ] } ],
              "buffers": [ { "byteLength": {{buffer.Length}}, "uri": "{{DataUri(buffer)}}" } ],
              "accessors": [ {{accessors}} ],
              "bufferViews": [ {{views}} ]{{more}}
            }
            """
        );

    [Fact]
    public void Read_LoadsTheSkin_ItsJoints_InverseBindMatrices_AndEachVertexsInfluences()
    {
        float[] secondBind = [.. Identity];
        secondBind[13] = -1;
        byte[] buffer = Concat(
            Floats(0, 0, 0, 1, 0, 0, 0, 1, 0),
            [0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0],
            Floats(1, 0, 0, 0, 1, 0, 0, 0, 0.5f, 0.5f, 0, 0),
            Floats(Identity),
            Floats(secondBind)
        );

        Model model = Read(
            File(
                buffer,
                "\"POSITION\": 0, \"JOINTS_0\": 1, \"WEIGHTS_0\": 2",
                """
                { "bufferView": 0, "componentType": 5126, "count": 3, "type": "VEC3" },
                { "bufferView": 1, "componentType": 5121, "count": 3, "type": "VEC4" },
                { "bufferView": 2, "componentType": 5126, "count": 3, "type": "VEC4" },
                { "bufferView": 3, "componentType": 5126, "count": 2, "type": "MAT4" }
                """,
                """
                { "buffer": 0, "byteOffset": 0, "byteLength": 36 },
                { "buffer": 0, "byteOffset": 36, "byteLength": 12 },
                { "buffer": 0, "byteOffset": 48, "byteLength": 48 },
                { "buffer": 0, "byteOffset": 96, "byteLength": 128 }
                """,
                """
                ,
                "skins": [ { "name": "legs", "joints": [ 1, 2 ], "inverseBindMatrices": 3, "skeleton": 1 } ]
                """
            )
        );

        ModelSkin skin = Assert.Single(model.Skins);
        Assert.Equal("legs", skin.Name);
        Assert.Equal([1, 2], skin.Joints);
        Assert.Equal(1, skin.Skeleton);
        Assert.Equal(Matrix4x4.Identity, skin.InverseBindMatrices[0]);
        Assert.Equal(Matrix4x4.CreateTranslation(0, -1, 0), skin.InverseBindMatrices[1]);
        Assert.Equal(0, model.Nodes[0].Skin);
        Assert.Equal(
            [
                new JointInfluences(0, 0, 0, 0, new Vector4(1, 0, 0, 0)),
                new JointInfluences(1, 0, 0, 0, new Vector4(1, 0, 0, 0)),
                new JointInfluences(0, 1, 0, 0, new Vector4(0.5f, 0.5f, 0, 0)),
            ],
            model.Meshes[0].Primitives[0].Influences.ToArray()
        );
        Assert.Equal(new NodeTransform(new Vector3(0, 1, 0), Quaternion.Identity, Vector3.One), model.Nodes[1].Rest);
        Assert.Equal(
            new NodeTransform(Vector3.Zero, new Quaternion(0, 0, 0.70710677f, 0.70710677f), new Vector3(1, 2, 1)),
            model.Nodes[2].Rest
        );
        Assert.DoesNotContain(model.Report.Notes, note => note.Kind == ModelLoadNoteKind.SkippedSkin);
    }

    [Fact]
    public void Read_WithoutInverseBindMatrices_GivesEachJointTheIdentity()
    {
        Model model = Read(
            File(
                Concat(Floats(0, 0, 0, 1, 0, 0, 0, 1, 0)),
                "\"POSITION\": 0",
                """{ "bufferView": 0, "componentType": 5126, "count": 3, "type": "VEC3" }""",
                """{ "buffer": 0, "byteOffset": 0, "byteLength": 36 }""",
                """, "skins": [ { "joints": [ 1, 2 ] } ]"""
            )
        );

        Assert.Equal([Matrix4x4.Identity, Matrix4x4.Identity], model.Skins[0].InverseBindMatrices);
        Assert.Null(model.Skins[0].Skeleton);
    }

    [Fact]
    public void Read_KeepsAVertexsStrongestFourInfluences_RenormalisedAndReported()
    {
        byte[] buffer = Concat(
            Floats(0, 0, 0, 1, 0, 0, 0, 1, 0),
            UShorts(0, 1, 2, 3, 0, 0, 0, 0, 0, 0, 0, 0),
            UShorts(4, 5, 6, 7, 0, 0, 0, 0, 0, 0, 0, 0),
            Floats(0.02f, 0.05f, 0.3f, 0.03f, 1, 0, 0, 0, 1, 0, 0, 0),
            Floats(0.25f, 0.12f, 0.15f, 0.08f, 0, 0, 0, 0, 0, 0, 0, 0)
        );

        Model model = Read(
            File(
                buffer,
                "\"POSITION\": 0, \"JOINTS_0\": 1, \"JOINTS_1\": 2, \"WEIGHTS_0\": 3, \"WEIGHTS_1\": 4",
                """
                { "bufferView": 0, "componentType": 5126, "count": 3, "type": "VEC3" },
                { "bufferView": 1, "componentType": 5123, "count": 3, "type": "VEC4" },
                { "bufferView": 2, "componentType": 5123, "count": 3, "type": "VEC4" },
                { "bufferView": 3, "componentType": 5126, "count": 3, "type": "VEC4" },
                { "bufferView": 4, "componentType": 5126, "count": 3, "type": "VEC4" }
                """,
                """
                { "buffer": 0, "byteOffset": 0, "byteLength": 36 },
                { "buffer": 0, "byteOffset": 36, "byteLength": 24 },
                { "buffer": 0, "byteOffset": 60, "byteLength": 24 },
                { "buffer": 0, "byteOffset": 84, "byteLength": 48 },
                { "buffer": 0, "byteOffset": 132, "byteLength": 48 }
                """,
                """, "skins": [ { "joints": [ 1, 2, 1, 2, 1, 2, 1, 2 ] } ]"""
            )
        );

        JointInfluences reduced = model.Meshes[0].Primitives[0].Influences.Span[0];
        Assert.Equal((2, 4, 6, 5), ((int)reduced.Joint0, (int)reduced.Joint1, (int)reduced.Joint2, (int)reduced.Joint3));
        Vector4 expected = new Vector4(0.3f, 0.25f, 0.15f, 0.12f) / 0.82f;
        Assert.True(Vector4.Distance(expected, reduced.Weights) < 1e-6f, $"{reduced.Weights}");
        Assert.Equal(new Vector4(1, 0, 0, 0), model.Meshes[0].Primitives[0].Influences.Span[1].Weights);
        ModelLoadNote note = Assert.Single(model.Report.Notes, note => note.Kind == ModelLoadNoteKind.ReducedInfluences);
        Assert.Contains("1 vertex", note.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Read_RefusesAJointNumberPastTheSkinsJoints()
    {
        byte[] buffer = Concat(
            Floats(0, 0, 0, 1, 0, 0, 0, 1, 0),
            [0, 0, 0, 0, 2, 0, 0, 0, 0, 0, 0, 0],
            Floats(1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0)
        );

        Assert.Throws<MalformedFileException>(() =>
            Read(
                File(
                    buffer,
                    "\"POSITION\": 0, \"JOINTS_0\": 1, \"WEIGHTS_0\": 2",
                    """
                    { "bufferView": 0, "componentType": 5126, "count": 3, "type": "VEC3" },
                    { "bufferView": 1, "componentType": 5121, "count": 3, "type": "VEC4" },
                    { "bufferView": 2, "componentType": 5126, "count": 3, "type": "VEC4" }
                    """,
                    """
                    { "buffer": 0, "byteOffset": 0, "byteLength": 36 },
                    { "buffer": 0, "byteOffset": 36, "byteLength": 12 },
                    { "buffer": 0, "byteOffset": 48, "byteLength": 48 }
                    """,
                    """, "skins": [ { "joints": [ 1, 2 ] } ]"""
                )
            )
        );
    }

    [Fact]
    public void Read_LoadsTheClipsChannels_AndReportsAChannelItCannotPlay()
    {
        byte[] buffer = Concat(
            Floats(0, 0, 0, 1, 0, 0, 0, 1, 0),
            Floats(0, 1, 2),
            Floats(0, 0, 0, 1, 0, 0, 2, 0, 0),
            Floats(0, 2),
            Floats([0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0.70710677f, 0.70710677f, 0, 0, 0, 0])
        );

        Model model = Read(
            File(
                buffer,
                "\"POSITION\": 0",
                """
                { "bufferView": 0, "componentType": 5126, "count": 3, "type": "VEC3" },
                { "bufferView": 1, "componentType": 5126, "count": 3, "type": "SCALAR" },
                { "bufferView": 2, "componentType": 5126, "count": 3, "type": "VEC3" },
                { "bufferView": 3, "componentType": 5126, "count": 2, "type": "SCALAR" },
                { "bufferView": 4, "componentType": 5126, "count": 6, "type": "VEC4" }
                """,
                """
                { "buffer": 0, "byteOffset": 0, "byteLength": 36 },
                { "buffer": 0, "byteOffset": 36, "byteLength": 12 },
                { "buffer": 0, "byteOffset": 48, "byteLength": 36 },
                { "buffer": 0, "byteOffset": 84, "byteLength": 8 },
                { "buffer": 0, "byteOffset": 92, "byteLength": 96 }
                """,
                """
                ,
                "skins": [ { "joints": [ 1, 2 ] } ],
                "animations": [ {
                  "name": "walk",
                  "samplers": [
                    { "input": 1, "output": 2 },
                    { "input": 3, "output": 4, "interpolation": "CUBICSPLINE" },
                    { "input": 1, "output": 2, "interpolation": "STEP" }
                  ],
                  "channels": [
                    { "sampler": 0, "target": { "node": 1, "path": "translation" } },
                    { "sampler": 1, "target": { "node": 2, "path": "rotation" } },
                    { "sampler": 2, "target": { "node": 2, "path": "scale" } },
                    { "sampler": 0, "target": { "node": 0, "path": "weights" } }
                  ]
                } ]
                """
            )
        );

        ModelAnimation clip = Assert.Single(model.Animations);
        Assert.Equal("walk", clip.Name);
        Assert.Equal(2, clip.Duration);
        Assert.Equal(3, clip.Channels.Count);
        AnimationChannel move = clip.Channels[0];
        Assert.Equal((1, AnimationPath.Translation, AnimationInterpolation.Linear), (move.Node, move.Path, move.Interpolation));
        Assert.Equal([0f, 1, 2], move.Times.ToArray());
        Assert.Equal([0f, 0, 0, 1, 0, 0, 2, 0, 0], move.Values.ToArray());
        AnimationChannel turn = clip.Channels[1];
        Assert.Equal((2, AnimationPath.Rotation, AnimationInterpolation.CubicSpline), (turn.Node, turn.Path, turn.Interpolation));
        Assert.Equal(24, turn.Values.Length);
        Assert.Equal(AnimationInterpolation.Step, clip.Channels[2].Interpolation);
        Assert.Contains(
            model.Report.Notes,
            note => note.Kind == ModelLoadNoteKind.SkippedAnimation && note.Message.Contains("weights")
        );
    }

    [Fact]
    public void Read_RefusesAChannelWhoseValuesDoNotMatchItsKeys()
    {
        byte[] buffer = Concat(Floats(0, 0, 0, 1, 0, 0, 0, 1, 0), Floats(0, 1, 2), Floats(0, 0, 0, 1, 0, 0));

        Assert.Throws<MalformedFileException>(() =>
            Read(
                File(
                    buffer,
                    "\"POSITION\": 0",
                    """
                    { "bufferView": 0, "componentType": 5126, "count": 3, "type": "VEC3" },
                    { "bufferView": 1, "componentType": 5126, "count": 3, "type": "SCALAR" },
                    { "bufferView": 2, "componentType": 5126, "count": 2, "type": "VEC3" }
                    """,
                    """
                    { "buffer": 0, "byteOffset": 0, "byteLength": 36 },
                    { "buffer": 0, "byteOffset": 36, "byteLength": 12 },
                    { "buffer": 0, "byteOffset": 48, "byteLength": 24 }
                    """,
                    """
                    ,
                    "animations": [ {
                      "samplers": [ { "input": 1, "output": 2 } ],
                      "channels": [ { "sampler": 0, "target": { "node": 1, "path": "translation" } } ]
                    } ]
                    """
                )
            )
        );
    }
}
