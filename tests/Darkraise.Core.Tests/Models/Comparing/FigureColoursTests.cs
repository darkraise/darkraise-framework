using System.Text;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Comparing;
using Darkraise.Models.Rendering;
using AlphaMode = Darkraise.Models.AlphaMode;

namespace Darkraise.Tests.Models.Comparing;

/// <summary>
/// The figure: a white coat in rows 80 to 180 with a red badge on its front, and a head in rows 20 to 80 with two dark
/// eyes. Its pictures are drawings of the model itself, so the right figure is exactly right.
/// </summary>
public sealed class FigureColoursTests
{
    private const string Front = """ "front": { "picture": "front", "centre": 100 } """;
    private const string Back = """ "back": { "picture": "back", "centre": 100 } """;
    private static readonly FaceBox Face = new("front", -28, 22, 28, 78);

    [Fact]
    public void Compare_TheFigureOfThePictures_Gives0()
    {
        FigureColours result = FigureColours.Compare(Figure().Build(), Pictures(Front, Back), Face);

        Assert.Equal(["front", "back"], result.Views.Select(view => view.Name));
        Assert.Equal((0.0, 0.0), (result.Mean, result.Face!.Difference));
        Assert.All(result.Parts, part => Assert.Equal(part.Picture, part.Model));
        Assert.Null(FigureColours.Compare(Figure().Build(), Pictures(Front)).Face);
    }

    [Theory]
    [InlineData(false, "coat", "badge")]
    [InlineData(true, "figure#2", "figure#3")]
    public void Compare_APartInAWrongColour_IsNamedWithBothColours(bool isOneMesh, string coat, string badge)
    {
        // The green badge is small and very wrong; the coat, a little too dark, is large.
        MadeFigure wrong = Figure(badge: new RenderColor(30, 160, 60, 255), coat: new RenderColor(215, 215, 215, 255));
        Model model = isOneMesh ? ModelPieces.TakeApart(wrong.BuildAsOne()) : wrong.Build();

        FigureColours result = FigureColours.Compare(model, Pictures(Front));

        PartColour its = Assert.Single(result.Parts, part => part.Part == badge);
        Assert.True(its.Picture.R > 150 && its.Picture.G < 80, $"{its.Picture} is red");
        Assert.True(its.Model.G > 120 && its.Model.R < 80, $"{its.Model} is green");
        Assert.InRange(its.Difference, 80, 160);
        Assert.Equal((120, 139, 20 * 20), (its.FromRow, its.ToRow, its.Area));
        Assert.Equal(20, its.Middle, 6);
        PartColour other = Assert.Single(result.Parts, part => part.Part == coat);
        Assert.InRange(other.Difference, 4, 20);
        Assert.Equal(
            result.Views[0].Parts.Sum(part => part.Difference * part.Area) / result.Views[0].Parts.Sum(part => part.Area),
            result.Mean,
            6
        );
        Assert.Contains($"part {badge}, rows 120 to 139 around 20: #", its.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Compare_AFaceWithoutItsEyes_MissesTheBarAndSaysWhere()
    {
        FaceColours face = FigureColours.Compare(Figure(eyes: false).Build(), Pictures(Front), Face).Face!;

        Assert.True(face.Difference > 25, $"{face.Difference}");
        FaceField[] eyes = [.. face.Worst.Take(2).OrderBy(field => field.Middle)];
        Assert.InRange(eyes[0].Middle, -16, -8);
        Assert.InRange(eyes[1].Middle, 8, 16);
        Assert.All(eyes, eye => Assert.InRange(eye.Row, 45, 55));
        Assert.True(eyes[0].Picture.R < 100 && eyes[0].Model!.Value.R > 150);
    }

    [Fact]
    public void Compare_AFaceWithOneEye_IsToldFirstOfAllAtThatEye()
    {
        MadeFigure figure = Figure(eyes: false).Box("eye.R", -17, -7, -26, -20, 45, 55).Coloured(40, 60, 120);

        FaceField worst = FigureColours.Compare(figure.Build(), Pictures(Front), Face).Face!.Worst[0];

        Assert.InRange(worst.Middle, 8, 16);
        Assert.InRange(worst.Row, 45, 55);
        Assert.True(worst.Difference > 40, worst.ToString());
        Assert.True(worst.Picture.R < 100 && worst.Model!.Value.R > 150, worst.ToString());
    }

    [Fact]
    public void Compare_AFaceInAColourFartherOffThanBlackFromWhite_IsThereAndInThatColour()
    {
        Model blue = new MadeFigure().Oval("head", 0, 0, 50, 60, 50, 60).Coloured(20, 20, 250).Build();

        FaceColours face = FigureColours.Compare(blue, Pictures(Front), Face).Face!;

        Assert.Equal(1, face.Covered);
        Assert.True(face.Difference > 100, $"{face.Difference}");
        Assert.True(face.Worst[0].Model!.Value.B > 200, face.Worst[0].ToString());
    }

    [Fact]
    public void Compare_ASeeThroughPartInAWrongColour_IsNamed()
    {
        Model sheer = new MadeFigure()
            .Oval("head", 0, 0, 50, 60, 50, 60)
            .Coloured(240, 200, 180)
            .Box("coat", -40, 40, -20, 20, 80, 180)
            .Coloured(20, 20, 200)
            .SeeThrough(0.9f)
            .Build();

        FigureColours result = FigureColours.Compare(sheer, Pictures(Front));

        Assert.Equal("coat", result.Parts[0].Part);
        Assert.InRange(result.Parts[0].Difference, 60, 160);
        Assert.True(result.Mean > 40, $"{result.Mean}");
    }

    [Fact]
    public void Compare_WhereAFilledPictureIsTransparent_ThereIsNoColourToMiss()
    {
        // The cut-out missed a hole in the coat and one in the forehead; the file adds them to the figure.
        const string Filled = """
            "front": { "picture": "front", "centre": 100,
                       "fill": [[[65, 100], [85, 100], [85, 118], [65, 118]], [[92, 26], [108, 26], [108, 40], [92, 40]]] }
            """;
        ReferenceSet pictures = Pictures(
            [Filled],
            (x, y) => (x is >= 65 and < 85 && y is >= 100 and < 118) || (x is >= 92 and < 108 && y is >= 26 and < 40)
        );

        FigureColours result = FigureColours.Compare(Figure().Build(), pictures, Face);

        Assert.True(pictures.Views[0].Figure[75, 110] && pictures.Views[0].Figure[100, 32]);
        Assert.Equal(0, result.Mean);
        // Of a field beside the hole the picture has a part alone, so its mean is not quite that of the model's whole one.
        Assert.InRange(result.Face!.Worst[0].Difference, 0, 1);
    }

    [Theory]
    [InlineData(0, "head")]
    [InlineData(255, "lashes")]
    public void Compare_ACardThatIsCutOut_DoesNotStandForWhatIsSeenThroughIt(byte alpha, string blamed)
    {
        // A card before a head in a wrong colour, its picture all clear or all there.
        Model figure = new MadeFigure()
            .Oval("head", 0, 0, 50, 60, 50, 60)
            .Coloured(20, 20, 250)
            .Box("lashes", -30, 30, -40, -39, 20, 80)
            .Coloured(255, 255, 255)
            .Build();
        byte[] picture = new DrawnPicture(8, 8).Draw((_, _) => true, (_, _) => (30, 160, 60, alpha)).Png();
        var model = new Model
        {
            Nodes = figure.Nodes,
            SceneRoots = figure.SceneRoots,
            Meshes = figure.Meshes,
            Materials =
            [
                figure.Materials[0],
                figure.Materials[1] with
                {
                    AlphaMode = AlphaMode.Mask,
                    BaseColorTexture = new TextureSlot(0, 0),
                },
            ],
            Textures = [new ModelTexture(0, TextureSampler.Default)],
            Images = [new ModelImage { MimeType = "image/png", Data = picture }],
        };

        FigureColours result = FigureColours.Compare(model, Pictures(Front));

        Assert.Equal(blamed, Assert.Single(result.Parts).Part);
        Assert.Equal(alpha == 0, result.Parts[0].Model.B > 200);
    }

    [Fact]
    public void Compare_AFaceMovedByTwoDots_IsStillTheFace()
    {
        FaceColours face = FigureColours.Compare(Figure(eyesAt: 2).Build(), Pictures(Front), Face).Face!;

        Assert.InRange(face.Difference, 0, 1);
    }

    [Fact]
    public void Compare_APartThatIsNotTheFace_CoversLittleOfIt()
    {
        Model figure = Figure().Build();

        Assert.Equal(1, FigureColours.Compare(figure, Pictures(Front), Face).Face!.Covered);
        Assert.Equal(0, FigureColours.Compare(ModelParts.Only(figure, "badge"), Pictures(Front), Face).Face!.Covered);
        Assert.InRange(FigureColours.Compare(ModelParts.Only(figure, "head"), Pictures(Front), Face).Face!.Covered, 0.9, 1);
    }

    [Fact]
    public void Has_IsSaidOfAModelThatIsNotGrey()
    {
        Assert.False(FigureColours.Has(new MadeFigure().Box("a", -5, 5, -5, 5, 0, 10).Build()));
        Assert.False(FigureColours.Has(new MadeFigure().Box("a", -5, 5, -5, 5, 0, 10).Coloured(90, 90, 90).Build()));
        Assert.True(FigureColours.Has(new MadeFigure().Box("a", -5, 5, -5, 5, 0, 10).Coloured(90, 90, 95).Build()));
        Model painted = new()
        {
            Nodes = [new ModelNode { Name = "a", Mesh = 0 }],
            SceneRoots = [0],
            Meshes = [new ModelMesh { Primitives = [new MeshPrimitive { Material = 0 }] }],
            Materials = [new ModelMaterial { BaseColorTexture = new TextureSlot(0, 0) }],
        };
        Assert.True(FigureColours.Has(painted));
    }

    [Fact]
    public void Compare_WhatIsLeftOut_DoesNotCount()
    {
        const string LeftOut = """
            "front": { "picture": "front", "centre": 100, "leaveOut": [[[60, 80], [140, 80], [140, 180], [60, 180]]] }
            """;
        Model wrong = Figure(coat: new RenderColor(20, 20, 200, 255)).Build();

        Assert.True(FigureColours.Compare(wrong, Pictures(Front)).Mean > 40);
        FigureColours result = FigureColours.Compare(wrong, Pictures(LeftOut));

        Assert.Equal(0, result.Mean);
        Assert.DoesNotContain(result.Parts, part => part.Part is "coat" or "badge");
    }

    [Fact]
    public void Compare_AModelThatIsNowhere_IsNoAgreement()
    {
        Model elsewhere = new MadeFigure().Box("coat", 60, 90, -20, 20, 80, 180).Coloured(255, 255, 255).Build();

        FigureColours result = FigureColours.Compare(elsewhere, Pictures(Front), Face);

        Assert.Equal((100.0, 100.0), (result.Mean, result.Face!.Difference));
        Assert.Null(result.Face.Worst[0].Model);
    }

    [Fact]
    public void Compare_AFaceThatIsNotThere_IsRefusedInWords()
    {
        ReferenceSet pictures = Pictures(Front);
        Model model = Figure().Build();

        string view = Assert
            .Throws<ArgumentException>(() => FigureColours.Compare(model, pictures, Face with { View = "top" }))
            .Message;
        string box = Assert
            .Throws<ArgumentException>(() => FigureColours.Compare(model, pictures, new FaceBox("front", -90, 0, -70, 10)))
            .Message;

        Assert.StartsWith("the face is looked for in the view top, and there is only front", view, StringComparison.Ordinal);
        Assert.StartsWith("the box of the face, front:-90,0,-70,10, holds nothing", box, StringComparison.Ordinal);
    }

    [Fact]
    public void Compare_Cancelled_Stops()
    {
        using var stop = new CancellationTokenSource();
        ReferenceSet pictures = Pictures(Front);
        stop.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => FigureColours.Compare(Figure().Build(), pictures, Face, stop.Token));
    }

    private static MadeFigure Figure(RenderColor? badge = null, RenderColor? coat = null, bool eyes = true, double eyesAt = 0)
    {
        (RenderColor red, RenderColor white) = (badge ?? new(200, 30, 40, 255), coat ?? new(240, 240, 240, 255));
        MadeFigure figure = new MadeFigure()
            .Oval("head", 0, 0, 50, 60, 50, 60)
            .Coloured(240, 200, 180)
            .Box("coat", -40, 40, -20, 20, 80, 180)
            .Coloured(white.R, white.G, white.B)
            .Box("badge", 10, 30, -21, -19, 120, 140)
            .Coloured(red.R, red.G, red.B);
        return eyes
            ? figure
                .Box("eye.R", eyesAt - 17, eyesAt - 7, -26, -20, 45, 55)
                .Coloured(40, 60, 120)
                .Box("eye.L", eyesAt + 7, eyesAt + 17, -26, -20, 45, 55)
                .Coloured(40, 60, 120)
            : figure;
    }

    /// <summary>The right figure as these views show it: outlines first, for the cameras, then the drawings through them.</summary>
    private static ReferenceSet Pictures(params string[] views) => Pictures(views, (_, _) => false);

    /// <summary>The same with places where the drawings are transparent.</summary>
    private static ReferenceSet Pictures(string[] views, Func<int, int, bool> isHole)
    {
        ReferenceSet outlines = Read(views, _ => new DrawnPicture(200, 200).Box(60, 20, 140, 180).Png());
        using IPreparedModel model = new SoftwareRenderer().Prepare(Figure().Build(), default);
        var drawn = new Dictionary<string, byte[]>();
        foreach (ReferenceView view in outlines.Views)
        {
            var camera = new ReferenceCamera(outlines, view, model.Bounds);
            using PixelBuffer image = camera.Draw(model, new RenderOptions { Lighting = FigureColours.Light }, default);
            DrawnPicture picture = new DrawnPicture(200, 200).Draw(
                (_, _) => true,
                (x, y) =>
                {
                    if (isHole(x, y))
                        return default;
                    ReadOnlySpan<byte> pixel = image.GetRow(0, y + camera.Top).Slice((x + camera.Left) * 4, 4);
                    return (pixel[2], pixel[1], pixel[0], pixel[3]);
                }
            );
            drawn[view.Name] = picture.Png();
        }

        return Read(views, name => drawn[name]);
    }

    private static ReferenceSet Read(string[] views, Func<string, byte[]> pictures)
    {
        string file = $$"""{ "metresPerDot": 0.01, "groundRow": 200, {{string.Join(", ", views)}} }""";
        return ReferenceSet.Read(Encoding.UTF8.GetBytes(file), name => ByteSource.FromMemory(pictures(name)));
    }
}
