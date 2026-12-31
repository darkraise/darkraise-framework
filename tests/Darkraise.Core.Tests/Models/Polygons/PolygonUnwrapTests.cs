using System.Numerics;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Fbx;
using Darkraise.Models.Painting;
using Darkraise.Models.Polygons;
using static Darkraise.Tests.Models.Polygons.Polygons;

namespace Darkraise.Tests.Models.Polygons;

public sealed class PolygonUnwrapTests
{
    private const int Side = 256;

    [Fact]
    public void EveryTriangleHasAPlaceOfItsOwn_AndPiecesLieApart()
    {
        PolygonMesh laid = new UnwrapStep(Side).Run(Together(Cube(), Scaled(Cube(), 0.4f, new Vector3(3, 0, 0))));

        CheckPlaces(laid, apart: 8);
    }

    [Fact]
    public void CrumbsSmallerThanTheirGaps_AreDrawnLarger_WithNarrowerOnes()
    {
        // Three hundred pieces; with eight texels between any two there is room for 441 of one cell, and no more.
        PolygonMesh crumbs = Together([.. Enumerable.Range(0, 50).Select(i => Scaled(Cube(), 0.1f, new Vector3(i, 0, 0)))]);

        PolygonMesh laid = new UnwrapStep(Side).Run(crumbs);

        CheckPlaces(laid, apart: 4);
        TextureLayout wide = TextureLayout.Of(laid.ToModel(default), Side);
        Assert.True(Covered(laid) > 1.5 * wide.Used, $"{Covered(laid)} of the sheet, with wide gaps {wide.Used}");

        static double Covered(PolygonMesh mesh) =>
            mesh.Uvs[0].Values.ToArray().Chunk(3).Sum(at => Math.Abs(Cross(at[1] - at[0], at[2] - at[0])) / 2);
    }

    /// <summary>Every triangle has texels of its own, and between two pieces lie so many that are nobody's.</summary>
    private static void CheckPlaces(PolygonMesh laid, int apart)
    {
        Vector2[] uvs = laid.Uvs[0].Values.ToArray();
        int[] pieceOf = Pieces(laid);

        int[] owners = new int[Side * Side];
        Array.Fill(owners, -1);
        int[] texels = new int[uvs.Length / 3];
        for (int t = 0; t < texels.Length; t++)
        {
            Assert.All(uvs[(t * 3)..((t * 3) + 3)], uv => Assert.True(uv is { X: >= 0 and <= 1, Y: >= 0 and <= 1 }));
            for (int at = 0; at < owners.Length; at++)
            {
                if (!Holds(uvs.AsSpan(t * 3, 3), new Vector2((at % Side) + 0.5f, (at / Side) + 0.5f) / Side))
                    continue;
                Assert.True(owners[at] < 0 || Shares(laid, owners[at], t), $"{owners[at]} and {t} lie on each other");
                owners[at] = t;
                texels[t]++;
            }
        }

        Assert.All(texels, count => Assert.True(count > 0));
        for (int at = 0; at < owners.Length; at++)
        {
            for (int far = 0; far < apart * apart && owners[at] >= 0; far++)
            {
                (int x, int y) = ((at % Side) + (far % apart), (at / Side) + (far / apart));
                if (x < Side && y < Side && owners[(y * Side) + x] is >= 0 and int other)
                    Assert.Equal(pieceOf[owners[at]], pieceOf[other]);
            }
        }
    }

    [Fact]
    public void FacesAndPointsStay_AndNoPictureIsMirrored()
    {
        PolygonMesh cube = Triangled(Cube());

        PolygonMesh laid = new UnwrapStep(Side).Run(cube);

        Assert.Equal(cube.Points.ToArray(), laid.Points.ToArray());
        Assert.Equal(cube.Corners.ToArray(), laid.Corners.ToArray());
        Assert.Equal("UVMap", Assert.Single(laid.Uvs).Name);
        Vector2[] uvs = laid.Uvs[0].Values.ToArray();
        for (int t = 0; t < uvs.Length; t += 3)
            Assert.True(Cross(uvs[t + 1] - uvs[t], uvs[t + 2] - uvs[t]) > 0, $"triangle {t / 3} is mirrored");
    }

    [Fact]
    public void LargerFacesAreCut_AndOldLayersAndTheirPicturesGo()
    {
        PolygonMesh square = With(Of([new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), new(0, 1, 0)], [0, 1, 2, 3]), new Vector2[4]);
        var picture = new PolygonPicture(new byte[] { 1 }, TextureSampler.Default);
        PolygonMesh dressed = square.With(materials: [new PolygonMaterial("a", Vector3.One) { ColourPicture = picture }]);

        PolygonMesh laid = new UnwrapStep(64).Run(dressed);

        Assert.Equal([3, 3], laid.Sizes.ToArray());
        Assert.Null(laid.Materials[0].ColourPicture);
        Assert.Equal(6, Assert.Single(laid.Uvs).Values.Length);
    }

    [Fact]
    public void TooManyPiecesForASheet_AreRefused_AndSoIsNoSurface()
    {
        PolygonMesh crumbs = Together([.. Enumerable.Range(0, 300).Select(i => Scaled(Cube(), 0.1f, new Vector3(i, 0, 0)))]);
        PolygonMesh nothing = Of([Vector3.Zero, Vector3.One], [0, 1, 0]);

        Assert.Throws<ModelLimitExceededException>(() => new UnwrapStep(64).Run(crumbs));
        Assert.Throws<MalformedFileException>(() => new UnwrapStep(64).Run(nothing));
    }

    [Fact]
    public void TheSeamsSurviveAnFbxFile()
    {
        PolygonMesh laid = new UnwrapStep(Side).Run(Triangled(Cube()));
        using var stream = new MemoryStream();
        FbxWriter.Write(laid, stream);

        PolygonMesh back = PolygonModel.Open(
            ModelReaderRegistry.CreateDefault().Read(ByteSource.FromMemory(stream.ToArray()), ".fbx")
        );

        Vector2[] uvs = laid.Uvs[0].Values.ToArray();
        Vector2[] read = back.Uvs[0].Values.ToArray();
        Assert.Equal(uvs.Length, read.Length);
        Assert.All(uvs.Zip(read), pair => Assert.True(Vector2.Distance(pair.First, pair.Second) < 1e-6f));
        Assert.Equal(laid.Points.Length, back.Points.Length);
    }

    [Theory]
    [InlineData("66", "steps[0].size: a multiple of 4")]
    [InlineData("32", "steps[0].size")]
    [InlineData("16384", "steps[0].size")]
    public void AWrongSize_IsRefusedAtItsPlace(string size, string said)
    {
        string file = $$"""{{Triangle}}, "steps": [{ "do": "unwrap", "size": {{size}} }]""";

        Assert.Contains(said, Assert.ThrowsAny<FileFormatException>(() => Read(file)).Message, StringComparison.Ordinal);
    }

    /// <summary>For each triangle its piece: those that share an edge on the sheet are one.</summary>
    private static int[] Pieces(PolygonMesh mesh)
    {
        int[] piece = [.. Enumerable.Range(0, mesh.Sizes.Length)];
        for (int a = 0; a < piece.Length; a++)
        for (int b = 0; b < a; b++)
        {
            if (!Shares(mesh, a, b))
                continue;
            (int from, int to) = (piece[a], piece[b]);
            piece = Array.ConvertAll(piece, p => p == from ? to : p);
        }

        return piece;
    }

    private static bool Shares(PolygonMesh mesh, int a, int b)
    {
        Vector2[] uvs = mesh.Uvs[0].Values.ToArray();
        return uvs[(a * 3)..((a * 3) + 3)].Intersect(uvs[(b * 3)..((b * 3) + 3)]).Count() >= 2;
    }

    private static bool Holds(ReadOnlySpan<Vector2> triangle, Vector2 at) =>
        Cross(triangle[1] - triangle[0], at - triangle[0]) >= 0
        && Cross(triangle[2] - triangle[1], at - triangle[1]) >= 0
        && Cross(triangle[0] - triangle[2], at - triangle[2]) >= 0;

    private static float Cross(Vector2 a, Vector2 b) => (a.X * b.Y) - (a.Y * b.X);
}
