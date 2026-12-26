using System.Text;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Comparing;

namespace Darkraise.Tests.Models.Comparing;

/// <summary>
/// The figure: a body 80 dots wide and 40 deep in rows 80 to 180, an oval head over it, a foot towards the front. Its
/// edges lie a fifth of a dot inside the pictures', so that the far-off viewer sees exactly the drawn pixels.
/// </summary>
public sealed class OutlineComparisonTests
{
    private const string Front = """ "front": { "picture": "front", "centre": 100 } """;
    private const string Left = """ "left": { "picture": "left", "centre": 90 } """;
    private const string Back = """ "back": { "picture": "back", "centre": 100 } """;
    private const string Right = """ "right": { "picture": "right", "centre": 110 } """;

    [Fact]
    public void Compare_TheFigureOfThePictures_Gives100InEveryView()
    {
        OutlineComparison result = OutlineComparison.Compare(
            Figure().Build(),
            Read([Front, Left, Back, Right], Body(100), Side(90, 1), Body(100), Side(110, -1))
        );

        Assert.Equal(["front", "left", "back", "right"], result.Views.Select(view => view.Name));
        Assert.Equal([100.0, 100, 100, 100], result.Views.Select(view => view.Agreement));
        Assert.Equal((100.0, 100.0), (result.Mean, result.Ceiling));
        Assert.All(result.Views, view => Assert.Empty(view.Faults));
        Assert.All(result.Views, view => Assert.Equal((0L, 0L), (view.Extra, view.Missing)));
    }

    [Fact]
    public void Compare_AnOvalHead_FitsItsEllipse()
    {
        Model model = Figure().Oval("head", 0, 0, 50, 60, 50, 60).Build();

        OutlineComparison result = OutlineComparison.Compare(
            model,
            Read([Front], Body(100).Draw((x, y) => Math.Pow((x - 100) / 30, 2) + Math.Pow((y - 50) / 30, 2) < 1, Grey))
        );

        Assert.InRange(result.Mean, 99, 100);
        Assert.Empty(result.Views[0].Faults);
    }

    [Fact]
    public void Compare_SixDotsTooWideOnItsLeft_AreReportedThereAndNowhereElse()
    {
        Model model = Figure().Box("bulge", 39, 45.8, -10, 10, 100.2, 139.8).Build();

        OutlineComparison result = OutlineComparison.Compare(model, Read([Front, Left, Back], Body(100), Side(90, 1), Body(100)));

        foreach (OutlineView view in (OutlineView[])[result.Views[0], result.Views[2]])
        {
            OutlineFault fault = Assert.Single(view.Faults);
            Assert.Equal((view.Name, true, 100, 139), (fault.View, fault.TooWide, fault.FromRow, fault.ToRow));
            Assert.Equal((OutlineSide.OwnLeft, 6.0, 6, 43.0), (fault.Side, fault.Dots, fault.MostDots, fault.Middle));
            Assert.Equal("bulge", fault.Part);
            Assert.Equal((240L, 0L), (view.Extra, view.Missing));
            Assert.Equal(100.0 * 8000 / 8240, view.Agreement, 6);
        }

        Assert.Empty(result.Views[1].Faults);
        Assert.Equal(100, result.Views[1].Agreement);
        Assert.Equal(
            "front, rows 100 to 139, its own left around 43: 6 dots too wide, 6 at row 100, part bulge",
            result.Views[0].Faults[0].ToString()
        );
    }

    [Fact]
    public void Compare_AGapAtItsBack_IsReportedWithThePartBesideIt()
    {
        DrawnPicture left = Side(90, 1).Box(110, 120, 118, 150);
        DrawnPicture right = Side(110, -1).Box(82, 120, 90, 150);

        OutlineComparison result = OutlineComparison.Compare(Figure().Build(), Read([Left, Right], left, right));

        Assert.All(
            result.Views,
            view =>
            {
                OutlineFault fault = Assert.Single(view.Faults);
                Assert.Equal((false, 120, 149, 8.0), (fault.TooWide, fault.FromRow, fault.ToRow, fault.Dots));
                Assert.Equal((OutlineSide.Back, 24.0, "body"), (fault.Side, fault.Middle, fault.Part));
                Assert.Equal((0L, 240L), (view.Extra, view.Missing));
            }
        );
    }

    [Fact]
    public void Compare_TooWideAllRound_NamesBothSides()
    {
        Model model = new MadeFigure().Box("body", -49.8, 49.8, -19.8, 19.8, 80.2, 179.8).Build();

        OutlineView view = OutlineComparison.Compare(model, Read([Front], Body(100).Box(90, 60, 110, 80))).Views[0];

        Assert.Equal(
            [(true, OutlineSide.OwnRight, 10.0), (true, OutlineSide.OwnLeft, 10.0)],
            view.Faults.Where(fault => fault.TooWide).Select(fault => (fault.TooWide, fault.Side, fault.Dots))
        );
    }

    [Fact]
    public void Compare_WhatIsLeftOut_DoesNotCount()
    {
        Model model = Figure().Box("bulge", 39, 45.8, -10, 10, 100.2, 139.8).Build();
        const string LeftOut = """
            "front": { "picture": "front", "centre": 100, "leaveOut": [[[138, 95], [150, 95], [150, 145], [138, 145]]] }
            """;

        OutlineView view = OutlineComparison.Compare(model, Read([LeftOut], Body(100))).Views[0];

        Assert.Equal((100.0, 0L), (view.Agreement, view.Extra));
        Assert.Empty(view.Faults);
    }

    [Fact]
    public void Compare_NothingLeftToCompare_IsNoAgreement()
    {
        const string LeftOut = """
            "front": { "picture": "front", "centre": 100, "leaveOut": [[[0, 0], [200, 0], [200, 200], [0, 200]]] }
            """;

        Assert.Equal(0, OutlineComparison.Compare(Figure().Build(), Read([LeftOut], Body(100))).Mean);
    }

    [Fact]
    public void Compare_NearEye_SeesTheFigureFromTheEyeRow()
    {
        // 500 dots away, the box's front is 100 dots nearer: everything on it is 1.25 times as far from the eye's place.
        Model model = new MadeFigure().Box("box", -40, 40, -100, 100, 20, 180).Build();
        ReferenceSet references = Read(
            [""" "front": { "picture": "front", "centre": 100.3 } """],
            new DrawnPicture(220, 240).Box(50, 15, 150, 215),
            """ "distance": 500, "eyeRow": 40.2, """
        );

        OutlineView view = OutlineComparison.Compare(model, references).Views[0];

        Assert.Equal(100, view.Agreement);
    }

    [Fact]
    public void Compare_WhatSticksOutOfThePicture_Counts()
    {
        Model model = Figure().Box("pole", -120, 120, -10, 10, 100.2, 109.8).Build();

        OutlineView view = OutlineComparison.Compare(model, Read([Front], Body(100))).Views[0];

        Assert.Equal(1600, view.Extra);
        Assert.Equal(100.0 * 8000 / 9600, view.Agreement, 6);
    }

    [Fact]
    public void Compare_Cancelled_Stops()
    {
        using var stop = new CancellationTokenSource();
        ReferenceSet references = Read([Front], Body(100));
        stop.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => OutlineComparison.Compare(Figure().Build(), references, stop.Token));
    }

    [Fact]
    public void Sheet_ShowsReferenceModelAndDifference()
    {
        Model model = Figure().Box("bulge", 39, 45.8, -10, 10, 100.2, 139.8).Build();
        ReferenceSet references = Read([Front, Left], Body(100), Side(90, 1).Box(110, 120, 118, 150));

        using PixelBuffer sheet = ComparisonSheet.Draw(model, references, OutlineComparison.Compare(model, references), 200);

        Assert.Equal(PixelFormat.Rgba8, sheet.Format);
        int[] rows = [.. Enumerable.Range(0, 3).Select(row => (row * (200 + ComparisonSheet.Gap)) + 100)];
        Assert.Equal(rows[2] + 100, sheet.Height);
        // The drawn figure is 60 of 255; the model a lit grey, so brighter; both over the same ground.
        Assert.Contains(((byte)60, (byte)60, (byte)60), Colours(sheet, rows[0]));
        Assert.DoesNotContain(ComparisonSheet.TooWide, Colours(sheet, rows[0]));
        Assert.DoesNotContain(((byte)60, (byte)60, (byte)60), Colours(sheet, rows[1]));
        Assert.Contains(ComparisonSheet.TooWide, Colours(sheet, rows[2]));
        Assert.Contains(ComparisonSheet.TooNarrow, Colours(sheet, rows[2]));
        Assert.Contains(ComparisonSheet.Shared, Colours(sheet, rows[2]));
    }

    private static HashSet<(byte R, byte G, byte B)> Colours(PixelBuffer sheet, int row)
    {
        ReadOnlySpan<byte> pixels = sheet.GetRow(0, row);
        var colours = new HashSet<(byte, byte, byte)>();
        for (int x = 0; x < sheet.Width; x++)
            colours.Add((pixels[x * 4], pixels[(x * 4) + 1], pixels[(x * 4) + 2]));
        return colours;
    }

    private static (double R, double G, double B, double A) Grey(int x, int y) => (60, 60, 60, 255);

    private static MadeFigure Figure() =>
        new MadeFigure().Box("body", -39.8, 39.8, -19.8, 19.8, 80.2, 179.8).Box("foot", -30, 30, -39.8, -15, 170.2, 179.8);

    /// <summary>The figure from the front or the back.</summary>
    private static DrawnPicture Body(double centre) => new DrawnPicture(200, 200).Box(centre - 40, 80, centre + 40, 180);

    /// <summary>The figure from a side; its back lies to the right when <paramref name="back"/> is 1, else to the left.</summary>
    private static DrawnPicture Side(double centre, int back)
    {
        double toe = centre - (40 * back);
        double body = centre - (20 * back);
        return new DrawnPicture(200, 200)
            .Box(centre - 20, 80, centre + 20, 180)
            .Box(Math.Min(toe, body), 170, Math.Max(toe, body), 180);
    }

    private static ReferenceSet Read(string[] views, params DrawnPicture[] pictures) => Read(views, pictures, "");

    private static ReferenceSet Read(string[] views, DrawnPicture picture, string more) => Read(views, [picture], more);

    private static ReferenceSet Read(string[] views, DrawnPicture[] pictures, string more)
    {
        int next = 0;
        string file = $$"""{ "metresPerDot": 0.01, "groundRow": 200, {{more}} {{string.Join(", ", views)}} }""";
        return ReferenceSet.Read(Encoding.UTF8.GetBytes(file), _ => ByteSource.FromMemory(pictures[next++].Png()));
    }
}
