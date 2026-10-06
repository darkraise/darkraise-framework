using System.Globalization;
using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

/// <summary>
/// The arithmetic behind the rulers (FR-UI-09). A ruler that paints beautifully and steps wrongly looks
/// correct in a screenshot and is useless to measure with, which is why the step choice is a pure
/// function tested here rather than something only the on-screen check could see.
/// </summary>
public sealed class RulerScaleTests
{
    /// <summary>
    /// The requirement's own words are "rulers in px/in/cm (PPI-driven)". This is what PPI-driven
    /// means: the same inch is 300 document pixels on a 300 PPI document and 72 on a 72 PPI one, so two
    /// pictures of identical pixel size rule differently depending on what they say they are.
    /// </summary>
    [Theory]
    [InlineData(RulerUnit.Pixels, 300, 1.0)]
    [InlineData(RulerUnit.Inches, 300, 300.0)]
    [InlineData(RulerUnit.Inches, 72, 72.0)]
    [InlineData(RulerUnit.Centimeters, 254, 100.0)] // 254 PPI is exactly 100 px per cm
    public void AUnitIsWorthItsOwnNumberOfDocumentPixels(
        RulerUnit unit,
        double ppi,
        double expected
    )
    {
        Assert.Equal(expected, RulerScale.DocumentPixelsPerUnit(unit, ppi), 6);
    }

    /// <summary>
    /// The step must coarsen as the view zooms OUT and refine as it zooms in, or the labels either
    /// collide into a smear or thin out to three across the whole ruler. Asserted as a monotonic
    /// relationship rather than against fixed numbers, so the ladder can be retuned without rewriting
    /// the test that guards its purpose.
    /// </summary>
    [Fact]
    public void TheStepCoarsensAsTheViewZoomsOut()
    {
        double atFullSize = RulerScale.MajorStepDocumentPx(1.0, RulerUnit.Pixels, 72);
        double zoomedIn = RulerScale.MajorStepDocumentPx(8.0, RulerUnit.Pixels, 72);
        double zoomedOut = RulerScale.MajorStepDocumentPx(0.125, RulerUnit.Pixels, 72);

        Assert.True(
            zoomedIn < atFullSize,
            $"at 800% the step is {zoomedIn} and at 100% it is {atFullSize} — zooming in must refine it"
        );
        Assert.True(
            zoomedOut > atFullSize,
            $"at 12.5% the step is {zoomedOut} and at 100% it is {atFullSize} — zooming out must coarsen it"
        );
    }

    /// <summary>
    /// The property the ladder exists for, stated directly: whatever the zoom, two labelled ticks are
    /// far enough apart on SCREEN to read. Swept across the whole zoom ladder rather than spot-checked,
    /// because the failure would be at one rung nobody happened to try.
    /// </summary>
    [Theory]
    [InlineData(RulerUnit.Pixels, 72)]
    [InlineData(RulerUnit.Inches, 300)]
    [InlineData(RulerUnit.Centimeters, 96)]
    public void LabelledTicksAreNeverCloserThanSixtyFourPixels(RulerUnit unit, double ppi)
    {
        for (double scale = 0.01; scale <= 32.0; scale *= 1.3)
        {
            double step = RulerScale.MajorStepDocumentPx(scale, unit, ppi);
            Assert.True(
                step * scale >= 64.0,
                $"at scale {scale:0.###} with {unit} at {ppi} PPI the labelled step is {step} document "
                    + $"px, which is {step * scale:0.#} screen px apart — the labels would collide"
            );
        }
    }

    [Fact]
    public void TicksLandOnRoundNumbers_EvenWhenTheRulerStartsMidway()
    {
        // A deliberately unround origin: the ticks must still fall on multiples of the step rather than
        // on wherever the view happens to begin.
        var ticks = RulerScale
            .Ticks(originDocumentPx: 37.4, lengthPhysicalPx: 800, scale: 1.0, RulerUnit.Pixels, 72)
            .ToList();

        Assert.NotEmpty(ticks);
        double step = RulerScale.MajorStepDocumentPx(1.0, RulerUnit.Pixels, 72);
        foreach (var major in ticks.Where(t => t.IsMajor))
            Assert.Equal(0, major.DocumentPosition % step, 3);
    }

    [Fact]
    public void OnlyMajorTicksAreLabelled()
    {
        var ticks = RulerScale.Ticks(0, 800, 1.0, RulerUnit.Pixels, 72).ToList();

        Assert.Contains(ticks, t => t.IsMajor && t.Label is not null);
        Assert.Contains(ticks, t => !t.IsMajor);
        Assert.All(ticks, t => Assert.Equal(t.IsMajor, t.Label is not null));
    }

    /// <summary>
    /// Labels are in the UNIT, not in document pixels: a ruler set to inches on a 300 PPI document
    /// labels 300 document pixels as "1". Getting this backwards is the failure a screenshot would not
    /// show, because the ticks would still be evenly spaced.
    /// </summary>
    [Fact]
    public void LabelsReadInTheChosenUnit()
    {
        var ticks = RulerScale
            .Ticks(0, 2000, 1.0, RulerUnit.Inches, 300)
            .Where(t => t.IsMajor)
            .ToList();

        var atOneInch = ticks.FirstOrDefault(t => Math.Abs(t.DocumentPosition - 300) < 0.001);
        Assert.NotNull(atOneInch.Label);
        // Asserted as a VALUE, not as exact text. The step here is half an inch, so the label reads
        // "1.0" rather than "1" — and that is correct, because "1" beside "0.5" would read as a
        // different precision. What must hold is that 300 document pixels denotes one inch.
        Assert.Equal(
            1.0,
            double.Parse(atOneInch.Label, System.Globalization.CultureInfo.CurrentCulture),
            6
        );
    }

    /// <summary>
    /// Decimals come from the STEP, so a whole-unit ruler reads "2" rather than "2.0000" and a
    /// fine-stepped one does not round two neighbouring labels to the same text.
    /// </summary>
    [Fact]
    public void LabelPrecisionFollowsTheStep()
    {
        var coarse = RulerScale
            .Ticks(0, 800, 1.0, RulerUnit.Pixels, 72)
            .Where(t => t.IsMajor && t.DocumentPosition > 0)
            .ToList();
        Assert.All(coarse, t => Assert.DoesNotContain(".", t.Label));

        // Zoomed far in on an inch ruler the step is a fraction of an inch, so labels must carry
        // decimals or every one of them would read the same.
        var fine = RulerScale
            .Ticks(0, 400, 24.0, RulerUnit.Inches, 300)
            .Where(t => t.IsMajor)
            .Select(t => t.Label)
            .ToList();
        Assert.Equal(fine.Count, fine.Distinct().Count());
    }

    /// <summary>
    /// The lead is where the CANVAS's leading edge sits inside the ruler's own content. One of the two
    /// bands has to own the corner square where they meet, and the one that does starts a whole band
    /// before the canvas — so its zero is not its own leading edge, and a ruler that ignores the lead
    /// rules the entire edge off by exactly that much. The offset is silent: every tick is in the right
    /// ORDER, at the wrong place, which reads as a ruler that is merely miscalibrated.
    /// </summary>
    [Theory]
    [InlineData(0.0)]
    [InlineData(18.0)]
    public void TheDocumentOriginPaintsAtTheCanvasEdgeNotTheRulerEdge(double lead)
    {
        Assert.Equal(
            lead,
            RulerScale.OffsetDip(
                documentPosition: 250,
                originDocumentPx: 250,
                scale: 0.37,
                leadDip: lead,
                dpiScale: 1.5
            ),
            6
        );
    }

    /// <summary>
    /// The paint path and the guide drag-out path are inverses of each other: one asks where a document
    /// coordinate lands in the band, the other asks what document coordinate a press in the band means.
    /// A ruler whose two directions disagree drops a guide somewhere other than where it was released.
    /// </summary>
    [Theory]
    [InlineData(1.0, 0.0, 1.0)]
    [InlineData(0.125, 18.0, 1.5)]
    [InlineData(8.0, 18.0, 2.0)]
    public void TheTwoDirectionsAgree(double scale, double lead, double dpi)
    {
        const double Origin = -37.5;
        double offset = RulerScale.OffsetDip(412.25, Origin, scale, lead, dpi);

        Assert.Equal(412.25, RulerScale.DocumentAt(offset, Origin, scale, lead, dpi), 6);
    }

    [Fact]
    public void ADegenerateViewYieldsNothingRatherThanSpinning()
    {
        Assert.Empty(RulerScale.Ticks(0, 800, scale: 0, RulerUnit.Pixels, 72));
        Assert.Empty(RulerScale.Ticks(0, 0, scale: 1.0, RulerUnit.Pixels, 72));
    }

    /// <summary>
    /// Just left of the origin a plain format yields "-0", which reads as a typo. Pinned because it is
    /// visible in the ordinary case of scrolling slightly past the top-left corner.
    /// </summary>
    [Fact]
    public void ThereIsNoNegativeZeroLabel()
    {
        var ticks = RulerScale.Ticks(-200, 800, 1.0, RulerUnit.Pixels, 72);

        Assert.DoesNotContain(ticks, t => t.Label == "-0");
    }

    [Theory]
    [InlineData(800, 600)]
    [InlineData(12000, 9000)]
    public void TheRulerIsWideEnoughForItsLargestNumber(int w, int h)
    {
        int thickness = RulerControl.ThicknessFor(new SizeI(w, h));
        var t = ThemeManager.Current;
        var widest = ThemeRenderer.Instance.MeasureText(
            Math.Max(w, h).ToString(CultureInfo.InvariantCulture),
            RulerControl.LabelSize,
            t.FontWeightNormal
        );
        Assert.True(thickness >= widest.Width + 6);
        Assert.True(thickness >= RulerControl.ThicknessPx);
    }

    [Fact]
    public void EveryDocumentUpToFourDigitsGetsTheBandTheEmptyWindowHas()
    {
        // Opening or switching between ordinary documents must not move the canvas: a band that grew
        // from three digits to four would shift every pixel of the picture by the difference.
        int empty = new RulerControl(RulerOrientation.Vertical).Width;
        Assert.Equal(empty, RulerControl.ThicknessFor(new SizeI(800, 600)));
        Assert.Equal(empty, RulerControl.ThicknessFor(new SizeI(9000, 6000)));
        Assert.Equal(empty, new RulerControl(RulerOrientation.Horizontal).Height);
    }
}
