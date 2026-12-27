using System.Collections;
using System.Diagnostics;
using System.Numerics;
using Darkraise.Imaging.Pixels;
using Darkraise.Models;
using Darkraise.Models.Comparing;
using Darkraise.Models.Rendering;
using AlphaMode = Darkraise.Models.AlphaMode;

namespace Darkraise.Tests.Models.Comparing;

public sealed class PartSpecksTests
{
    /// <summary>The figure's feet stand at this row, its head reaches row 0: about as many dots as pixels are drawn.</summary>
    private const int Ground = 1_000;

    [Fact]
    public void Find_APinThroughASheet_IsToldWithBothPartsItsSideAndItsPlace()
    {
        PartSpecks specks = PartSpecks.Find(Pinned().Build());

        PartSpeck speck = Assert.Single(specks.All);
        Assert.Equal(("pin", "sheet", 0.0), (speck.Part, speck.Around, speck.Turn));
        FigurePlace place = PlaceOf(speck);
        Assert.InRange(place.X, 29, 31);
        Assert.InRange(place.Y, -23.5, -22.9);
        Assert.InRange(place.Row, 299, 301);
        // The cap that comes through is 6.7 dots wide.
        Assert.InRange(Dots(speck), 25, 45);
    }

    [Fact]
    public void Find_TheSameFigureAsOneMesh_WorksThroughItsPieces()
    {
        Model whole = Pinned().BuildAsOne();

        Assert.Empty(PartSpecks.Find(whole).All);

        Model apart = ModelPieces.TakeApart(whole);
        PartSpeck speck = Assert.Single(PartSpecks.Find(apart).All);
        // The oval has the most triangles, then come the two boxes in their order.
        Assert.Equal(("figure#1", "figure#3"), (speck.Part, speck.Around));
    }

    [Fact]
    public void Find_AButtonThatLiesOnTheSheet_IsNone()
    {
        MadeFigure figure = Dressed().Oval("button", 30, -24, 300, 7, 2, 7);

        Assert.Empty(PartSpecks.Find(figure.Build()).All);
    }

    [Fact]
    public void Find_AHandBeforeATrunk_IsNone()
    {
        // The arm goes on inside its sleeve; what is seen of it, the hand, is far too large for a speck.
        MadeFigure figure = Dressed().Box("sleeve", 20, 300, -60, -30, 480, 540).Box("arm", -20, 290, -50, -40, 490, 530);

        Assert.Empty(PartSpecks.Find(figure.Build()).All);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void Find_APlaceBesideTheBackground_IsNone(bool hasLid, int count)
    {
        // The plate comes through a gap of 8 by 8 dots. Without the lid the gap is open to the background above it.
        MadeFigure figure = new MadeFigure(Ground)
            .Box("plate", -90, 90, -22.5, -20, 4, Ground)
            .Box("front", -100, -4, -23, -22, 0, Ground)
            .Box("front", 4, 100, -23, -22, 0, Ground)
            .Box("front", -4, 4, -23, -22, 12, Ground);
        if (hasLid)
            figure.Box("front", -4, 4, -23, -22, 0, 4);

        Assert.Equal(count, PartSpecks.Find(figure.Build()).All.Count);
    }

    [Fact]
    public void Find_ABodySeenThroughAGapBeforeIt_IsNone()
    {
        // The same gap, and the plate lies 8 dots behind it: nothing comes through anything.
        MadeFigure figure = new MadeFigure(Ground)
            .Box("plate", -90, 90, -14, -12, 0, Ground)
            .Box("front", -100, -4, -23, -22, 0, Ground)
            .Box("front", 4, 100, -23, -22, 0, Ground)
            .Box("front", -4, 4, -23, -22, 0, 300)
            .Box("front", -4, 4, -23, -22, 308, Ground);

        Assert.Empty(PartSpecks.Find(figure.Build()).All);
    }

    [Fact]
    public void Find_ANeedleAsThinInsideAsOutside_IsToldFromASideThatShowsItsLength()
    {
        MadeFigure figure = Dressed().Box("needle", 28.5, 31.5, -25, 0, 298, 302);

        PartSpeck speck = Assert.Single(PartSpecks.Find(figure.Build()).All);

        Assert.Equal(("needle", "sheet"), (speck.Part, speck.Around));
        Assert.NotEqual(0, speck.Turn);
    }

    [Fact]
    public void Find_APlaceSeenOnlyBetweenTheMainSides_IsTold()
    {
        // Three posts stand before the pin where the viewer of 0, 45 and 315 degrees would see it.
        MadeFigure figure = Pinned()
            .Box("post", -17, 3, -62, -60, 200, 400)
            .Box("post", 24, 36, -62, -60, 200, 400)
            .Box("post", 57, 77, -62, -60, 200, 400);

        PartSpeck speck = Assert.Single(PartSpecks.Find(figure.Build()).All);

        Assert.Equal(("pin", "sheet"), (speck.Part, speck.Around));
        Assert.True(speck.Turn is 22.5 or 337.5, $"seen from {speck.Turn}");
    }

    [Fact]
    public void Find_APlaceOfOneOrTwoDots_IsNotWorthTelling()
    {
        // The cap that comes through is 1.9 dots wide.
        MadeFigure figure = Dressed().Oval("pin", 30, -20, 300, 16, 6.04, 16);

        Assert.Empty(PartSpecks.Find(figure.Build()).All);
    }

    [Fact]
    public void Find_TellsTheLargestFirst_AndAPlaceSeenFromSeveralSidesOnce()
    {
        // Both stand out by 2.2 dots, enough to be seen from three sides each.
        MadeFigure figure = new MadeFigure(Ground)
            .Box("body", -150, 150, -150, 150, 0, Ground)
            .Oval("small", -40, -132.2, 400, 8, 40, 8)
            .Oval("large", 40, 132.2, 600, 10, 40, 10);

        PartSpecks specks = PartSpecks.Find(figure.Build());

        Assert.Equal(["large", "small"], specks.All.Select(speck => speck.Part));
        Assert.Equal([180, 0], specks.All.Select(speck => speck.Turn));
        Assert.All(specks.All, speck => Assert.Equal("body", speck.Around));
        Assert.True(specks.All[0].Area > specks.All[1].Area);
    }

    [Fact]
    public void Find_TwoPlacesOfOnePart_AreTwo()
    {
        MadeFigure figure = Dressed().Oval("bar", 30, -20, 300, 16, 6.6, 16).Oval("bar", 30, -20, 700, 16, 6.6, 16);

        PartSpecks specks = PartSpecks.Find(figure.Build());

        Assert.Equal([300, 700], specks.All.Select(speck => (int)Math.Round(PlaceOf(speck).Row)).Order());
    }

    [Theory]
    [InlineData("pin")]
    [InlineData("sheet")]
    public void Find_APartThatItsMaterialCuts_IsNotJudged_AndNamed(string part)
    {
        // How much of such a part is really there its triangles do not say.
        MadeFigure figure = part == "sheet" ? Dressed().Coloured(200, 0, 0) : Dressed();
        figure.Oval("pin", 30, -20, 300, 16, 6.6, 16);
        Model model = (part == "pin" ? figure.Coloured(200, 0, 0) : figure).Build();
        Model cut = With(
            model,
            material => material with { AlphaMode = AlphaMode.Mask, BaseColorTexture = new TextureSlot(0, 0) }
        );

        PartSpecks specks = PartSpecks.Find(cut);

        Assert.Empty(PartSpecks.Find(model).NotJudged);
        Assert.Single(PartSpecks.Find(model).All);
        Assert.Empty(specks.All);
        Assert.Equal([part], specks.NotJudged);
    }

    [Fact]
    public void Find_AMaterialThatCouldCutButHasNothingToCutWith_IsJudgedAsAnyOther()
    {
        Model model = Dressed().Coloured(0, 200, 0).Oval("pin", 30, -20, 300, 16, 6.6, 16).Coloured(200, 0, 0).Build();

        PartSpecks specks = PartSpecks.Find(With(model, material => material with { AlphaMode = AlphaMode.Mask }));

        Assert.Equal("pin", Assert.Single(specks.All).Part);
        Assert.Empty(specks.NotJudged);
    }

    [Fact]
    public void Find_AModelOfNothing_HasNone() => Assert.Empty(PartSpecks.Find(new Model()).All);

    [Fact]
    public void Find_AWrongHeight_IsRefused()
    {
        Model model = Pinned().Build();

        Assert.Throws<ArgumentOutOfRangeException>(() => PartSpecks.Find(model, 255));
        Assert.Throws<ArgumentOutOfRangeException>(() => PartSpecks.Find(model, PartSpecks.MostHeight + 1));
    }

    [Fact]
    public void Find_AtTheLeastHeight_StillTellsAPlace()
    {
        // The cap that comes through is 9 dots wide: 3 or 4 pixels there, where 5 are the most a place has.
        MadeFigure figure = Dressed().Oval("pin", 30, -20, 300, 21.5, 6.6, 21.5);

        Assert.Equal("pin", Assert.Single(PartSpecks.Find(figure.Build(), 256).All).Part);
    }

    [Fact]
    public void Look_HearsAStopInTheMiddleOfVeryLargeTriangles()
    {
        // One part of 900 triangles as large as the side, and two places of it at opposite corners: all of it is drawn.
        const int Height = 1_024;
        Vector3[] corners = [new(-20, 0, 0), new(20, 0, 0), new(20, 10, 0)];
        Model model = new MadeFigure(Ground)
            .Raw("many", corners, [.. Enumerable.Range(0, 2_700).Select(i => (uint)(i % 3))])
            .Box("wall", -2_000, 2_000, -4, -3, 0, Ground)
            .Build();
        var views = new SideViews(new ModelBounds(new Vector3(-20, 0, -1), new Vector3(20, 10, 1)), [0], Height);
        using var stop = new CancellationTokenSource();
        var nodes = new StoppingNodes([1, 2], stop);
        var search = new SpeckSearch(model, nodes, views, Height);
        using PixelBuffer image = PixelBuffer.Allocate(views.Widths[0], Height, PixelFormat.Bgra8);
        for (int y = 0; y < Height; y++)
        {
            Span<byte> row = image.GetRow(0, y);
            for (int x = 0; x < image.Width; x++)
            {
                bool isPlace =
                    (x is >= 40 and < 44 && y is >= 40 and < 44) || (x is >= 3_900 and < 3_904 && y is >= 980 and < 984);
                ((ReadOnlySpan<byte>)[(byte)(isPlace ? 1 : 2), 0, 0, 255]).CopyTo(row[(x * 4)..]);
            }
        }

        Assert.ThrowsAny<OperationCanceledException>(() => search.Look(0, image, [], stop.Token));

        // To its end the part takes many times as long.
        Assert.InRange(nodes.SinceAsked, TimeSpan.Zero, TimeSpan.FromSeconds(3));
    }

    [Fact]
    public void Find_HearsAStop() =>
        Assert.ThrowsAny<OperationCanceledException>(() =>
            PartSpecks.Find(Pinned().Build(), cancellationToken: new CancellationToken(canceled: true))
        );

    [Fact]
    public void Find_VeryManyPartsThatAllComeThrough_KeepsLittle()
    {
        // A hundred rows of a hundred studs through one wall, all of one mesh of eight triangles.
        const int Side = 100;
        Vector3[] corners =
        [
            new(0.045f, 0, 0),
            new(0, 0.045f, 0),
            new(-0.045f, 0, 0),
            new(0, -0.045f, 0),
            new(0, 0, 0.05f),
            new(0, 0, -0.05f),
        ];
        Model stud = new MadeFigure()
            .Raw("stud", corners, [0, 1, 4, 1, 2, 4, 2, 3, 4, 3, 0, 4, 1, 0, 5, 2, 1, 5, 3, 2, 5, 0, 3, 5])
            .BuildAsOne();
        Model wall = new MadeFigure(Ground).Box("wall", -500, 500, -3, 3, 0, Ground).BuildAsOne();
        var model = new Model
        {
            SceneRoots = [.. Enumerable.Range(0, (Side * Side) + 1)],
            Nodes =
            [
                .. Enumerable
                    .Range(0, Side * Side)
                    .Select(i => new ModelNode
                    {
                        Name = $"stud {i}",
                        Mesh = 0,
                        LocalTransform = Matrix4x4.CreateTranslation(((i % Side) * 0.1f) - 4.95f, ((i / Side) * 0.1f) + 0.05f, 0),
                    }),
                new ModelNode { Name = "wall", Mesh = 1 },
            ],
            Meshes = [stud.Meshes[0], wall.Meshes[0]],
        };
        long before = GC.GetAllocatedBytesForCurrentThread();

        PartSpecks specks = PartSpecks.Find(model);

        // Its two ends are one place: they are nearer to each other than two places are told apart from different sides.
        Assert.Equal(Side * Side, specks.All.Count);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 200_000_000);
    }

    private static MadeFigure Dressed() =>
        new MadeFigure(Ground).Box("body", -100, 100, -20, 20, 0, Ground).Box("sheet", -80, 80, -23, -22, 100, 900);

    /// <summary>The dressed figure with a pin that sits in the body and comes 0.3 dots through the sheet.</summary>
    private static MadeFigure Pinned() => Dressed().Oval("pin", 30, -20, 300, 16, 6.6, 16);

    private static FigurePlace PlaceOf(PartSpeck speck) => FigurePlace.Of(speck.Place, MadeFigure.MetresPerDot, Ground);

    private static double Dots(PartSpeck speck) => speck.Area / (MadeFigure.MetresPerDot * MadeFigure.MetresPerDot);

    /// <summary>The model with every material changed.</summary>
    private static Model With(Model model, Func<ModelMaterial, ModelMaterial> change) =>
        new()
        {
            Nodes = model.Nodes,
            SceneRoots = model.SceneRoots,
            Meshes = model.Meshes,
            Materials = [.. model.Materials.Select(change)],
        };

    /// <summary>The nodes of the parts; a short while after the first of them is asked for, the work is stopped.</summary>
    private sealed class StoppingNodes(int[] nodes, CancellationTokenSource stop) : IReadOnlyList<int>
    {
        private Stopwatch? _asked;

        public TimeSpan SinceAsked => _asked?.Elapsed ?? TimeSpan.MaxValue;

        public int Count => nodes.Length;

        public int this[int index]
        {
            get
            {
                if (_asked is null)
                {
                    _asked = Stopwatch.StartNew();
                    stop.CancelAfter(100);
                }

                return nodes[index];
            }
        }

        public IEnumerator<int> GetEnumerator() => ((IEnumerable<int>)nodes).GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
