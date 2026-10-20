using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>Spec §8.2: what the editor's rich tooltips say, and which of them carry a drawing.</summary>
[Collection("ThemeManager")]
public sealed class EditorTooltipsTests
{
    public EditorTooltipsTests() => ThemeInitializer.Initialize();

    private static IEnumerable<Control> Descendants(Control control)
    {
        yield return control;
        if (control is ContainerControl container)
            foreach (var child in container.Children)
            foreach (var found in Descendants(child))
                yield return found;
    }

    [Fact]
    public void ARailToolGetsARichTooltip_WithItsTitleChordAndDescription()
    {
        var button = new Button();

        var tooltip = EditorTooltips.Tool(button, ToolId.Brush, "B");

        Assert.Same(button, tooltip.Target);
        Assert.NotNull(tooltip.Content);
        Assert.Null(tooltip.Text);
        var tip = EditorTooltips.For(button)!;
        Assert.Same(tooltip, tip.Tooltip);
        Assert.Equal("Brush", tip.Title);
        Assert.Equal("B", tip.Chord);
        Assert.Equal(EditorTooltips.DescriptionFor(ToolId.Brush), tip.Description);
        Assert.False(tip.HasIllustration);
        Assert.Equal("Brush (B)", tip.PlainText);
    }

    [Theory]
    [InlineData(ToolId.Clone, nameof(RetouchDrawing.CloneStamp))]
    [InlineData(ToolId.HealingBrush, nameof(RetouchDrawing.Healing))]
    [InlineData(ToolId.SpotHeal, nameof(RetouchDrawing.SpotHealing))]
    public void TheRetouchToolsCarryTheirOwnDrawing(ToolId tool, string drawingName)
    {
        var button = new Button();

        var tooltip = EditorTooltips.Tool(button, tool, "S");

        Assert.True(EditorTooltips.For(button)!.HasIllustration);
        var illustration = Assert.Single(Descendants(tooltip.Content!).OfType<RetouchIllustration>());
        Assert.Equal(Enum.Parse<RetouchDrawing>(drawingName), illustration.Drawing);
    }

    [Fact]
    public void ContentAwareFillCarriesItsOwnDrawing()
    {
        var button = new Button();

        var tooltip = EditorTooltips.Command(button, CommandId.ContentAwareFill, "Content-Aware Fill");

        var illustration = Assert.Single(Descendants(tooltip.Content!).OfType<RetouchIllustration>());
        Assert.Equal(RetouchDrawing.ContentAwareFill, illustration.Drawing);

        var tip = EditorTooltips.For(button)!;
        Assert.True(tip.HasIllustration);
        Assert.Null(tip.Chord);
        Assert.False(string.IsNullOrEmpty(tip.Description));
    }

    [Fact]
    public void ACommandsChipIsItsDefaultChord()
    {
        var button = new Button();

        EditorTooltips.Command(button, CommandId.NewLayer, "New Layer");

        var tip = EditorTooltips.For(button)!;
        Assert.Equal("New Layer", tip.Title);
        Assert.Equal("Ctrl+Shift+N", tip.Chord);
        Assert.Equal("Ctrl+Shift+N", EditorTooltips.ChordFor(CommandId.NewLayer));
        Assert.Null(EditorTooltips.ChordFor(CommandId.DeleteLayer));
        Assert.False(string.IsNullOrEmpty(tip.Description));
    }

    [Fact]
    public void ARichToggleTakesItsOwnWords()
    {
        var button = new Button();

        EditorTooltips.Rich(button, "Layouts", null, "Switches, saves and resets panel layouts.");

        var tip = EditorTooltips.For(button)!;
        Assert.Equal("Layouts", tip.PlainText);
        Assert.Equal("Switches, saves and resets panel layouts.", tip.Description);
    }

    [Fact]
    public void EveryToolHasADescription_InUsSpelling()
    {
        foreach (var tool in Enum.GetValues<ToolId>())
        {
            string description = EditorTooltips.DescriptionFor(tool);
            Assert.False(string.IsNullOrWhiteSpace(description), $"{tool} has no description");
            Assert.NotEqual(tool.ToString(), description);
            Assert.DoesNotContain("colour", description, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void PlainAppendsTheChord()
    {
        Assert.Equal("Swap colors (X)", EditorTooltips.Plain("Swap colors", "X"));
        Assert.Equal("Reset", EditorTooltips.Plain("Reset", null));
    }

    [Fact]
    public void ReattachingReplacesWhatTheTargetSays()
    {
        var button = new Button();
        var first = EditorTooltips.Tool(button, ToolId.MarqueeRect, "M");

        EditorTooltips.Tool(button, ToolId.MarqueeEllipse, "M");

        Assert.Equal("Elliptical Marquee (M)", EditorTooltips.For(button)!.PlainText);
        Assert.Null(first.Target);
        Assert.Same(button, EditorTooltips.For(button)!.Tooltip.Target);
    }

    /// <summary>Two wells of four fills each (the well and its three bands), then each drawing's own marks: dots are
    /// filled ellipses, rings stroked ones, and Content-Aware Fill's hole a plate and two dashed frames.</summary>
    [Theory]
    [InlineData(nameof(RetouchDrawing.CloneStamp), 3, 2, 0)]
    [InlineData(nameof(RetouchDrawing.Healing), 1, 2, 0)]
    [InlineData(nameof(RetouchDrawing.SpotHealing), 1, 1, 0)]
    [InlineData(nameof(RetouchDrawing.ContentAwareFill), 0, 0, 2)]
    public void EachDrawingPaintsItsTwoWells_AndItsOwnMarks(string drawingName, int dots, int rings, int dashedFrames)
    {
        var ctx = new RecordingDrawingContext();

        var drawing = Enum.Parse<RetouchDrawing>(drawingName);

        new RetouchIllustration(drawing).PaintForTest(ctx, new Rectangle(0, 0, 248, 56));

        Assert.Equal(8, ctx.Fills.Count);
        Assert.All(ctx.Fills, fill => Assert.InRange(fill.X, 0f, 248f));
        Assert.Equal(dots, ctx.Ellipses.Count(e => e.Filled));
        Assert.Equal(rings, ctx.Ellipses.Count(e => !e.Filled));
        Assert.Equal(dashedFrames, ctx.DashedOutlines.Count);
    }

    [Theory]
    [InlineData(nameof(RetouchDrawing.CloneStamp))]
    [InlineData(nameof(RetouchDrawing.Healing))]
    [InlineData(nameof(RetouchDrawing.SpotHealing))]
    [InlineData(nameof(RetouchDrawing.ContentAwareFill))]
    public void EachDrawingPaintsOnlyThemeTokens(string drawingName)
    {
        var tokens = ThemeManager.Current;
        var allowed = new HashSet<Darkraise.Win32UI.Graphics.Color>
        {
            tokens.Surface2,
            tokens.BorderSubtle,
            tokens.ForegroundMuted,
            tokens.Foreground,
            tokens.BorderHover,
            tokens.Primary.Base,
        };
        var ctx = new RecordingDrawingContext();

        new RetouchIllustration(Enum.Parse<RetouchDrawing>(drawingName)).PaintForTest(ctx, new Rectangle(0, 0, 248, 56));

        var painted = ctx
            .Fills.Select(f => f.Color)
            .Concat(ctx.Lines.Select(l => l.Color))
            .Concat(ctx.RoundedFills.Select(r => r.Color))
            .Concat(ctx.Outlines.Select(o => o.Color))
            .Concat(ctx.Ellipses.Select(e => e.Color))
            .Concat(ctx.DashedOutlines.Select(o => o.Color))
            .ToList();
        Assert.NotEmpty(painted);
        Assert.Contains(tokens.Primary.Base, painted);
        Assert.All(painted, color => Assert.Contains(color, allowed));
    }

    [Fact]
    public void TheDrawingFitsInsideTheTooltip()
    {
        var drawing = new RetouchIllustration(RetouchDrawing.CloneStamp);
        int content = RichTooltip.Width - 2 * ThemeManager.Current.SpacingSm;

        Assert.True(drawing.Measure(new Size(int.MaxValue, int.MaxValue)).Width <= content);
        Assert.Equal(200, drawing.Measure(new Size(200, int.MaxValue)).Width);
        Assert.True(drawing.Measure(new Size(200, int.MaxValue)).Height > 0);
    }
}
