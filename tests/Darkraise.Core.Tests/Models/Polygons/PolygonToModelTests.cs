using System.Numerics;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Gltf;
using Darkraise.Models.Polygons;
using static Darkraise.Tests.Models.Polygons.Polygons;

namespace Darkraise.Tests.Models.Polygons;

/// <summary>A mesh with bones as a model for a GLB file, written and read again.</summary>
public sealed class PolygonToModelTests
{
    private static readonly byte[] Red = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8DwHwAFBQIAX8jx0gAAAABJRU5ErkJggg=="
    );

    [Fact]
    public void BonesWeightsAndPictures_AreReadAsTheyWere_AndEveryVertexStaysOne()
    {
        PolygonMesh mesh = Banner();

        Model model = Reread(mesh.ToSharedModel());
        PolygonMesh read = PolygonModel.Open(model, options: new PolygonModelOptions { Apart = true });

        Assert.Empty(model.Report.Notes);
        Assert.Equal(mesh.Skin!.Bones.Select(bone => (bone.Name, bone.Parent)), read.Skin!.Bones.Select(b => (b.Name, b.Parent)));
        foreach ((PolygonBone bone, PolygonBone same) in mesh.Skin.Bones.Zip(read.Skin.Bones))
        {
            Near(bone.Place, same.Place);
            float apart = MathF.Min((bone.Turn - same.Turn).Length(), (bone.Turn + same.Turn).Length());
            Assert.True(apart < 2e-6f, $"{bone} became {same}");
        }

        // Four corners meet in the middle, alike in all: a point of the mesh is a vertex of the file, and one here again.
        Assert.Equal(mesh.Points.Length, read.Points.Length);
        Dictionary<Vector2, int> pointAt = Enumerable.Range(0, mesh.Points.Length).ToDictionary(i => Flat(mesh.Points.Span[i]));
        for (int i = 0; i < read.Points.Length; i++)
        {
            int point = pointAt[Flat(read.Points.Span[i])];
            Near(mesh.Points.Span[point], read.Points.Span[i]);
            Assert.Equal(mesh.Skin.Weights.Span[point], read.Skin.Weights.Span[i]);
        }

        Assert.Equal(1, read.Skin.Unweighted);
        Assert.Equal("rig", read.Skin.Armature);
        Assert.Equal(Red, read.Materials[0].ColourPicture!.Data.ToArray());

        static Vector2 Flat(Vector3 v) => new(MathF.Round(v.X, 3), MathF.Round(v.Y, 3));
    }

    [Fact]
    public void CornersThatDifferInAnything_AndPointsOnOnePlace_StayApart()
    {
        PolygonMesh two = Of([new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), new(0, 1, 0)], [0, 1, 2], [0, 2, 3]);
        PolygonMesh seam = With(two, new(0, 0), new(1, 0), new(1, 1), new(0, 0), new(.5f, 1), new(0, 1));
        PolygonMesh bent = two.With(
            normals: new[] { Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitX, Vector3.UnitZ, Vector3.UnitZ }
        );
        Vector4 white = Vector4.One;
        PolygonMesh dyed = two.With(colours: [new("Col", new[] { white, white, white, default, white, white })]);
        PolygonMesh doubled = Of(
            [new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), new(0, 0, 0), new(1, 1, 0), new(0, 1, 0)],
            [0, 1, 2],
            [3, 4, 5]
        );

        Assert.Equal([4, 5, 5, 5, 6], new[] { two, seam, bent, dyed, doubled }.Select(Vertices));
        // To draw, no corner shares: a face keeps an edge of its own.
        Assert.Equal(6, two.ToModel().Meshes[0].Primitives[0].Positions.Length);

        static int Vertices(PolygonMesh mesh) => mesh.ToSharedModel().Meshes[0].Primitives[0].Positions.Length;
    }

    [Fact]
    public void AMeshWithoutNormals_GetsItsOwn_InAFileAlone()
    {
        MeshPrimitive written = Cube().ToSharedModel().Meshes[0].Primitives[0];

        Assert.Equal(8, written.Positions.Length);
        Assert.All(
            written.Positions.ToArray().Zip(written.Normals.ToArray()),
            corner => Near(Vector3.Normalize(corner.First), corner.Second)
        );
        Assert.Equal(0, Cube().ToModel().Meshes[0].Primitives[0].Normals.Length);
    }

    [Fact]
    public void ThePointsAtRest_AreThoseOfTheMesh_AlsoTheOneNoBoneMoves()
    {
        PolygonMesh mesh = Banner();
        Model model = mesh.ToModel();
        MeshPrimitive primitive = model.Meshes[0].Primitives[0];
        Matrix4x4[] world = [.. Enumerable.Range(0, model.Nodes.Count).Select(model.WorldTransform)];
        var joints = new Matrix4x4[model.Skins[0].Joints.Count];
        ModelPose.JointMatrices(model.Skins[0], world, joints);
        var positions = new Vector3[primitive.Positions.Length];

        ModelPose.Deform(primitive, primitive.Positions.Span, default, joints, positions, default);

        Assert.All(primitive.Positions.ToArray().Zip(positions), pair => Near(pair.First, pair.Second));
    }

    [Fact]
    public void AllJointsHangOnOneNode_AlsoWhenOneIsTheMesh_AndNoneMovesAPointTwice()
    {
        PolygonMesh mesh = Banner();
        JointInfluences[] weights = mesh.Skin!.Weights.ToArray();
        weights[1] = new JointInfluences(2, 0, 2, 2, new(.5f, .125f, .25f, .125f));

        Model model = mesh.With(skin: mesh.Skin.With(weights)).ToSharedModel();

        ModelSkin skin = Assert.Single(model.Skins);
        Assert.Contains(0, skin.Joints);
        int root = Assert.Single(model.SceneRoots);
        Assert.Equal("rig", model.Nodes[root].Name);
        Assert.All(skin.Joints, joint => Assert.Equal(root, Top(joint)));
        Assert.All(
            Enumerable.Range(0, model.Nodes.Count),
            node => Assert.All(model.Nodes[node].Children, child => Assert.Equal(node, model.Nodes[child].Parent))
        );
        JointInfluences twice = model.Meshes[0].Primitives[0].Influences.ToArray().Single(at => at.Weights.Y == .125f);
        Assert.Equal(new JointInfluences(2, 0, 0, 0, new(.875f, .125f, 0, 0)), twice);

        int Top(int node)
        {
            while (model.Nodes[node].Parent >= 0)
                node = model.Nodes[node].Parent;
            return node;
        }
    }

    [Fact]
    public void AMeshWithoutBones_HasNeitherSkinNorArmature()
    {
        Model model = Cube().ToSharedModel();

        Assert.Single(model.Nodes);
        Assert.Empty(model.Skins);
        Assert.Equal(0, model.Meshes[0].Primitives[0].Influences.Length);
    }

    /// <summary>A sheet of two by two squares on a chain of three bones, with a picture; no bone moves the first point.</summary>
    private static PolygonMesh Banner()
    {
        PolygonMesh sheet = Grid(2, 2);
        Vector2[] uvs = [.. sheet.Corners.ToArray().Select(p => new Vector2(sheet.Points.Span[p].X, sheet.Points.Span[p].Y) / 2)];
        JointInfluences[] weights =
        [
            .. Enumerable
                .Range(0, sheet.Points.Length)
                .Select(i =>
                    i == 0 ? default : new JointInfluences((ushort)(i % 3), (ushort)((i + 1) % 3), 0, 0, new(.75f, .25f, 0, 0))
                ),
        ];
        var picture = new PolygonPicture(Red, TextureSampler.Default);
        return sheet.With(
            uvs: [new("UVMap", uvs)],
            materials: [new PolygonMaterial("cloth", Vector3.One) { ColourPicture = picture }],
            normals: Enumerable.Repeat(Vector3.UnitZ, sheet.Corners.Length).ToArray(),
            skin: new PolygonSkin
            {
                Armature = "rig",
                Bones =
                [
                    new("top", 1, new(0, 2, .5f), Turn(1)),
                    new("pole", -1, new(1, 0, 0), Turn(2)),
                    new("end", 0, new(-3, 1, 2), Turn(3)),
                ],
                Weights = weights,
            }
        );
    }

    private static Model Reread(Model model)
    {
        using var file = new MemoryStream();
        Assert.Empty(GlbWriter.Write(model, file).Notes);
        using IByteSource source = ByteSource.FromMemory(file.ToArray());
        return new GltfReader().Read(source, new ModelReadOptions());
    }

    private static void Near(Vector3 expected, Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, actual) < 1e-5f, $"{expected} expected, {actual} is there");
}
