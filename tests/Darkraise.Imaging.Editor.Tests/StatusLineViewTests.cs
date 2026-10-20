using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

[Collection("ThemeManager")]
public sealed class StatusLineViewTests
{
    [Fact]
    public void TheLineIsTheStatusHeight_WithShiftCtrlAltChipsThenTheHint()
    {
        var status = new EditorStatus { Hint = "Drag to paint." };

        var line = StatusLineView.Build(status);

        Assert.Equal(EditorMetrics.StatusHeight, line.Root.Height);
        Assert.Equal(["Shift", "Ctrl", "Alt"], StatusLineView.ChipsForTest(line).Select(c => c.Text));
        Assert.Equal("Drag to paint.", StatusLineView.HintForTest(line).Text);
        Assert.All(StatusLineView.ChipsForTest(line), c => Assert.False(c.IsHeld));
        Assert.All(
            StatusLineView.ChipsForTest(line),
            c =>
            {
                Assert.Null(c.Fill);
                Assert.Equal(ThemeManager.Current.ForegroundSubtle, c.Outline);
                Assert.Equal(ThemeManager.Current.ForegroundMuted, c.Ink);
            }
        );
    }

    [Fact]
    public void HeldKeysLightTheirChipsInTheAccentsSoftFill()
    {
        var status = new EditorStatus();
        var line = StatusLineView.Build(status);

        status.Modifiers = KeyModifiers.Shift | KeyModifiers.Alt;

        var chips = StatusLineView.ChipsForTest(line);
        Assert.Equal([true, false, true], chips.Select(c => c.IsHeld));
        Assert.Equal(ThemeManager.Current.SelectionFill, chips[0].Fill);
        Assert.Null(chips[1].Fill);

        var ctx = new RecordingDrawingContext();
        chips[0].Paint(ctx, new Rectangle(0, 0, 40, EditorMetrics.ChipSize));
        Assert.Equal(ThemeManager.Current.Foreground, Assert.Single(ctx.Texts).Color);
        Assert.Null(chips[0].Outline);
        Assert.Equal(ThemeManager.Current.ForegroundSubtle, chips[1].Outline);

        status.Modifiers = KeyModifiers.None;

        Assert.False(chips[0].IsHeld);
        Assert.Null(chips[0].Fill);
        Assert.Equal(ThemeManager.Current.ForegroundSubtle, chips[0].Outline);
        var released = new RecordingDrawingContext();
        chips[0].Paint(released, new Rectangle(0, 0, 40, EditorMetrics.ChipSize));
        Assert.Equal(ThemeManager.Current.ForegroundMuted, Assert.Single(released.Texts).Color);
    }

    [Fact]
    public void AReleasedChipStrokesItsOutlineInsideItsBox_AndAHeldOneFillsInstead()
    {
        var status = new EditorStatus();
        var line = StatusLineView.Build(status);
        var chip = StatusLineView.ChipsForTest(line)[0];
        var area = new Rectangle(0, 0, 40, EditorMetrics.ChipSize);

        var released = new RecordingDrawingContext();
        chip.Paint(released, area);

        Assert.Equal(
            new RecordingDrawingContext.Outline(
                0.5f,
                0.5f,
                39f,
                EditorMetrics.ChipSize - 1,
                ThemeManager.Current.ForegroundSubtle,
                1f
            ),
            Assert.Single(released.RoundedOutlines)
        );
        Assert.Empty(released.RoundedFills);

        status.Modifiers = KeyModifiers.Shift;
        var held = new RecordingDrawingContext();
        chip.Paint(held, area);

        Assert.Empty(held.RoundedOutlines);
        Assert.Equal(
            new RecordingDrawingContext.RoundedFill(
                0f,
                0f,
                40f,
                EditorMetrics.ChipSize,
                ThemeManager.Current.RadiusSm,
                ThemeManager.Current.SelectionFill
            ),
            Assert.Single(held.RoundedFills)
        );
    }

    [Fact]
    public void TheHintFollowsTheStatus_UntilTheLineIsDetached()
    {
        var status = new EditorStatus();
        var line = StatusLineView.Build(status);

        status.Hint = "Click to zoom out.";
        Assert.Equal("Click to zoom out.", StatusLineView.HintForTest(line).Text);

        line.Attachment.Dispose();
        status.Hint = "Drag to pan the view.";

        Assert.Equal("Click to zoom out.", StatusLineView.HintForTest(line).Text);
    }
}
