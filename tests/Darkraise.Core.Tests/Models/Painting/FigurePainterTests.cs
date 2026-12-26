using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Building;
using Darkraise.Models.Gltf;
using Darkraise.Models.Painting;
using Darkraise.Models.Rendering;
using Darkraise.Tests.Models.Building;
using Darkraise.Tests.Models.Comparing;

namespace Darkraise.Tests.Models.Painting;

public sealed class FigurePainterTests
{
    private const string Paint = """ "paint": { "sheet": 512 } """;

    [Fact]
    public void Paint_PlainColours_AreOnTheSheetAndComeBackFromTheGlb()
    {
        (FigureFile file, BuiltFigure plain) = Doll(Paint);

        BuiltFigure painted = FigurePainter.Paint(file, plain);
        Model model = Read(painted.Glb());

        ModelMaterial material = Assert.Single(model.Materials);
        Assert.Equal(new TextureSlot(0, 0), material.BaseColorTexture);
        Assert.Equal(Vector4.One, material.BaseColorFactor);
        using PixelBuffer sheet = Sheet(model);
        Assert.Equal((512, 512), (sheet.Width, sheet.Height));
        var texture = SoftwareTexture.Create(sheet, srgb: true, default);
        TextureSampler sampler = Assert.Single(model.Textures).Sampler;
        foreach (BuiltPart part in painted.Parts)
        {
            Vector4 wanted = plain.Model.Materials[plain.Mesh(part.Name).Material!.Value].BaseColorFactor;
            MeshPrimitive mesh = Assert.Single(model.Meshes[model.Nodes[part.Node].Mesh!.Value].Primitives);
            // Points lie on the edges of pieces, where a sample mixes in what is beside them, on the next smaller level too.
            foreach (Vector2 place in Assert.Single(mesh.TexCoords).ToArray())
            foreach (float width in (float[])[0.5f, 2])
                Assert.True(
                    Vector4.Distance(wanted, texture.Sample(place, new(width / 512, 0), new(0, width / 512), sampler)) < 0.01f,
                    $"{part.Name} at {place * 512}"
                );
        }
    }

    [Fact]
    public void Paint_KeepsThePartsAndTheirPlacesInTheirShapes()
    {
        (FigureFile file, BuiltFigure plain) = Doll(Paint);

        BuiltFigure painted = FigurePainter.Paint(file, plain);

        Assert.Equal(plain.Parts, painted.Parts);
        Assert.InRange(painted.Sheet!.Used, 0.3, 1);
        for (int m = 0; m < plain.Model.Meshes.Count; m++)
        {
            (MeshPrimitive before, MeshPrimitive after) = (
                plain.Model.Meshes[m].Primitives[0],
                painted.Model.Meshes[m].Primitives[0]
            );
            Assert.Equal(after.Positions.Length, painted.Places[m].Length);
            Assert.Equal(before.Indices.Length, after.Indices.Length);
            for (int i = 0; i < before.Indices.Length; i++)
                Assert.Equal(
                    plain.Places[m].Span[(int)before.Indices.Span[i]],
                    painted.Places[m].Span[(int)after.Indices.Span[i]]
                );
        }
    }

    [Fact]
    public void Paint_TheSameFileTwice_IsTheSameBytes()
    {
        (FigureFile file, BuiltFigure plain) = Doll(Paint);

        Assert.Equal(FigurePainter.Paint(file, plain).Glb(), FigurePainter.Paint(file, Doll(Paint).Figure).Glb());
    }

    [Fact]
    public void Paint_Cancelled_Stops()
    {
        (FigureFile file, BuiltFigure plain) = Doll(Paint);

        Assert.ThrowsAny<OperationCanceledException>(() => FigurePainter.Paint(file, plain, new CancellationToken(true)));
    }

    [Theory]
    [InlineData("""{ "sheet": 100 }""", "paint.sheet: ")]
    [InlineData("""{ "sheet": 1022 }""", "paint.sheet: ")]
    [InlineData("""{ "sheets": 1024 }""", "'sheet'")]
    [InlineData("""{ "face": { "view": "front", "from": [-18, 30] } }""", "'to' is missing")]
    [InlineData("""{ "face": { "view": "front", "from": [18, 30], "to": [-18, 66] } }""", "paint.face.to: ")]
    [InlineData("[]", "paint: ")]
    public void AWrongPaint_IsNamedWithItsPlace(string paint, string says)
    {
        var error = Assert.Throws<MalformedFileException>(() => Doll($"\"paint\": {paint}"));

        Assert.Contains(says, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AFileWithoutPaint_IsNotPainted()
    {
        Assert.False(Figures.Read(FigureFormat.Doll).IsPainted);
        FigureFile file = Doll(
            """
            "paint": { "face": { "view": "front", "from": [-18, 30], "to": [18, 66] } }
            """
        ).File;
        Assert.True(file.IsPainted);
        Assert.Equal("front:-18,30,18,66", file.Face!.ToString());
    }

    [Theory]
    [InlineData(-60, 20, -40, 60, "holds nothing of the figure")]
    [InlineData(-3, 40, 4, 47, "7 by 7 dots")]
    public void AFaceBoxThatHoldsNoFace_IsRefusedWhenTheFileIsRead(int left, int top, int right, int bottom, string says)
    {
        byte[] picture = new DrawnPicture(160, 240).Box(60, 20, 100, 220).Png();
        string text = $$"""
            { "dlender": 1,
              "views": { "metresPerDot": 0.01, "groundRow": 220, "front": { "picture": "front", "centre": 80 } },
              "paint": { "face": { "view": "front", "from": [{{left}}, {{top}}], "to": [{{right}}, {{bottom}}] } },
              "parts": [{ "name": "body", "shape": "loft", "rows": { "20": [-20, 20, -10, 10], "220": [-20, 20, -10, 10] } }] }
            """;

        var error = Assert.Throws<MalformedFileException>(() => Figures.Read(text, null, _ => ByteSource.FromMemory(picture)));

        Assert.StartsWith("paint.face: ", error.Message, StringComparison.Ordinal);
        Assert.Contains(says, error.Message, StringComparison.Ordinal);
    }

    private static (FigureFile File, BuiltFigure Figure) Doll(string more)
    {
        FigureFile file = Figures.Read(
            FigureFormat.Doll.Replace("\"dlender\": 1,", $"\"dlender\": 1, {more},", StringComparison.Ordinal)
        );
        return (file, FigureBuilder.Build(file));
    }

    private static Model Read(byte[] glb) => ModelReaderRegistry.CreateDefault().Read(ByteSource.FromMemory(glb));

    private static PixelBuffer Sheet(Model model)
    {
        using IByteSource source = ByteSource.FromMemory(model.Images[model.Textures[0].Image!.Value].Data);
        return CodecRegistry.CreateDefault().DecodeToBuffer(source, 0, DecodeLimits.Default, PixelFormat.Rgba8);
    }
}
