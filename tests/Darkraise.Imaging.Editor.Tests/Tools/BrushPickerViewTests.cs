using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

/// <summary>Spec §7.7's brush picker: two scrub fields and the tip presets, bound to one tool's options.</summary>
[Collection("ThemeManager")]
public sealed class BrushPickerViewTests
{
    [Fact]
    public void TheFieldsOpenOnTheToolsCurrentValues()
    {
        var options = new BrushOptionsViewModel { Size = 35, Hardness = 0.4 };

        var picker = BrushPickerView.Build(options);
        using var attachment = picker.Attachment;

        Assert.Equal(35, picker.Size.Value);
        Assert.Equal(40, picker.Hardness.Value, 9);
        Assert.Equal("px", picker.Size.Unit);
        Assert.Equal("%", picker.Hardness.Unit);
    }

    [Fact]
    public void AToolChange_ClosesThePicker_SoItNeverEditsTheOldToolsOptions()
    {
        var tools = new ToolManager(new CommandDispatcher(), ToolContextTests.EmptyContext());
        tools.Attach();
        tools.Select(ToolId.Brush);
        var shown = new List<bool>();
        using var host = new BrushPickerHost(new Panel(), tools, (_, open) => shown.Add(open));
        var options = new BrushOptionsViewModel();
        host.Open(options, new PointD(10, 20));
        Assert.Same(options, host.Options);

        tools.Select(ToolId.Eraser);

        Assert.Null(host.Options);
        Assert.Equal([true, false], shown);
    }

    [Fact]
    public void ScrubbingAFieldWritesTheToolsOptions()
    {
        var options = new BrushOptionsViewModel();
        var picker = BrushPickerView.Build(options);
        using var attachment = picker.Attachment;

        picker.Size.Value = 60;
        picker.Hardness.Value = 25;

        Assert.Equal(60, options.Size);
        Assert.Equal(0.25, options.Hardness, 9);
    }

    [Fact]
    public void AChangeMadeElsewhereShowsInTheFields()
    {
        var options = new BrushOptionsViewModel();
        var picker = BrushPickerView.Build(options);
        using var attachment = picker.Attachment;

        options.Size = 80;
        options.Hardness = 0.5;

        Assert.Equal(80, picker.Size.Value);
        Assert.Equal(50, picker.Hardness.Value, 9);
    }

    [Fact]
    public void TheFourRoundPresetsSetHardnessAndKeepTheSize()
    {
        var options = new BrushOptionsViewModel { Size = 42 };
        var picker = BrushPickerView.Build(options);
        using var attachment = picker.Attachment;

        Assert.Equal(BrushPickerView.PresetHardness.Length, picker.Presets.Count);
        Assert.Equal(4, picker.Presets.Count);
        for (int i = 0; i < picker.Presets.Count; i++)
        {
            picker.Presets[i].ClickForTest();
            Assert.Equal(BrushPickerView.PresetHardness[i], options.Hardness, 9);
            Assert.Equal(42, options.Size);
        }
    }

    [Fact]
    public void ThePencilHasNoHardnessToOffer()
    {
        var options = new BrushOptionsViewModel(ToolId.Pencil);

        var picker = BrushPickerView.Build(options);
        using var attachment = picker.Attachment;

        Assert.False(picker.Hardness.Visible);
        Assert.All(picker.Presets, swatch => Assert.False(swatch.Visible));
    }

    [Fact]
    public void AfterDetachingTheFieldsNoLongerFollowTheOptions()
    {
        var options = new BrushOptionsViewModel();
        var picker = BrushPickerView.Build(options);

        picker.Attachment.Dispose();
        options.Size = 90;
        picker.Size.Value = 15;

        Assert.NotEqual(90, picker.Size.Value);
        Assert.Equal(90, options.Size);
    }

    [Fact]
    public void ThePreviewsDabsFitItsHeightAndCarryTheHardness()
    {
        var area = new Rectangle(0, 0, 200, 40);

        var dabs = BrushStrokePreview.Dabs(area, size: 500, hardness: 0.5);

        Assert.NotEmpty(dabs);
        Assert.All(
            dabs,
            dab =>
            {
                Assert.True(dab.Y - dab.Radius >= area.Y - 0.001 && dab.Y + dab.Radius <= area.Bottom + 0.001);
                Assert.Equal(dab.Radius * 0.5f, dab.Core, 3);
            }
        );
    }

    [Fact]
    public void ASmallBrushPreviewsAtItsOwnSize()
    {
        var dabs = BrushStrokePreview.Dabs(new Rectangle(0, 0, 200, 40), size: 6, hardness: 1);

        Assert.All(dabs, dab => Assert.Equal(3f, dab.Radius, 3));
    }

    [Fact]
    public void PaintingThePreviewAndTheSwatchesDoesNotThrow()
    {
        var picker = BrushPickerView.Build(new BrushOptionsViewModel());
        using var attachment = picker.Attachment;
        var ctx = new HeadlessDrawingContext();

        picker.Preview.PaintForTest(ctx, new Rectangle(0, 0, 200, 44));
        foreach (var swatch in picker.Presets)
            swatch.PaintForTest(ctx, new Rectangle(0, 0, 24, 24));
    }
}
