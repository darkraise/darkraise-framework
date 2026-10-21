using System.Text.Json;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using Xunit;
using Size = Darkraise.Win32UI.Layout.Size;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

/// <summary>Spec §7.6: where the context bar floats, which actions it builds and when they run.</summary>
[Collection("ThemeManager")]
public sealed class ContextBarTests
{
    private const int Gap = 8;

    public ContextBarTests() => ThemeInitializer.Initialize();

    [Fact]
    public void TheBarIsCentredUnderTheSelection()
    {
        var at = ContextBarPlacement.Place(new RectD(100, 100, 200, 100), 160, 32, 800, 600, Gap);

        Assert.Equal((120, 208), at);
    }

    [Fact]
    public void WithNoRoomBelow_TheBarGoesAbove()
    {
        var at = ContextBarPlacement.Place(new RectD(100, 500, 200, 90), 160, 32, 800, 600, Gap);

        Assert.Equal((120, 500 - Gap - 32), at);
    }

    [Fact]
    public void WithNoRoomAboveOrBelow_TheBarSitsAtTheViewportsFoot()
    {
        var at = ContextBarPlacement.Place(new RectD(0, 0, 800, 600), 160, 32, 800, 600, Gap);

        Assert.Equal((320, 600 - Gap - 32), at);
    }

    [Fact]
    public void NearAnEdge_TheBarIsClampedInsideTheViewport()
    {
        Assert.Equal(Gap, ContextBarPlacement.Place(new RectD(-50, 100, 40, 20), 160, 32, 800, 600, Gap).X);
        Assert.Equal(800 - Gap - 160, ContextBarPlacement.Place(new RectD(780, 100, 40, 20), 160, 32, 800, 600, Gap).X);
    }

    [Fact]
    public void ASelectionScrolledAboveTheViewport_PutsTheBarAtTheTop()
    {
        var at = ContextBarPlacement.Place(new RectD(100, -400, 200, 100), 160, 32, 800, 600, Gap);

        Assert.Equal(Gap, at.Y);
    }

    [Fact]
    public void AViewportNarrowerThanTheBar_PinsItToTheLeadingGap()
    {
        Assert.Equal(Gap, ContextBarPlacement.Place(new RectD(10, 10, 20, 20), 160, 32, 100, 600, Gap).X);
    }

    [Fact]
    public void EveryFeature_BuildsEveryAction()
    {
        var bar = new ContextBar(new CommandDispatcher(), EditorFeatures.All);

        Assert.Equal(
            [
                CommandId.Fill,
                CommandId.ContentAwareFill,
                CommandId.AddLayerMaskFromSelection,
                CommandId.InvertSelection,
                CommandId.Deselect,
            ],
            bar.Built
        );
        Assert.Equal([CommandId.SelectAll, CommandId.ReselectLast, CommandId.ToolQuickMask], bar.More);
    }

    [Fact]
    public void AnActionWhoseFeatureIsOff_IsNotBuilt()
    {
        var bar = new ContextBar(new CommandDispatcher(), EditorFeatures.Marquee);

        Assert.Equal([CommandId.InvertSelection, CommandId.Deselect], bar.Built);
        Assert.Equal([CommandId.SelectAll, CommandId.ReselectLast], bar.More);
        Assert.Null(bar.ButtonFor(CommandId.Fill));
    }

    [Fact]
    public void WithNoSelectionFeature_NothingIsBuilt_AndTheBarNeverShows()
    {
        var bar = new ContextBar(new CommandDispatcher(), EditorFeatures.None);

        Assert.Empty(bar.Built);
        Assert.Null(bar.Update(new RectD(10, 10, 20, 20), 800, 600, suppressed: false));
        Assert.False(bar.Root.Visible);
    }

    [Fact]
    public void WithNoSelectionFeature_ThereIsNoMoreButton()
    {
        var bar = new ContextBar(new CommandDispatcher(), EditorFeatures.None);

        Assert.Empty(bar.More);
        Assert.Null(bar.MoreButton);
    }

    [Fact]
    public void TheMoreButton_IsEnabledOnlyWhileOneOfItsCommandsCanRun()
    {
        var commands = new CommandDispatcher();
        bool canReselect = false;
        commands.Register(CommandId.ReselectLast, () => Task.CompletedTask, () => canReselect);
        var bar = new ContextBar(commands, EditorFeatures.All);

        bar.Update(new RectD(100, 100, 200, 100), 800, 600, suppressed: false);
        Assert.False(bar.MoreButton!.Enabled);

        canReselect = true;
        bar.Update(new RectD(100, 100, 200, 100), 800, 600, suppressed: false);
        Assert.True(bar.MoreButton.Enabled);
    }

    [Fact]
    public void IconOnlyActionsAreSquare_AndTheRestCarryText()
    {
        var bar = new ContextBar(new CommandDispatcher(), EditorFeatures.All);

        var deselect = bar.ButtonFor(CommandId.Deselect)!;
        Assert.Equal("", deselect.Text);
        Assert.Equal(ButtonSize.Sm, deselect.Size);
        Assert.Equal("Content-Aware Fill", bar.ButtonFor(CommandId.ContentAwareFill)!.Text);
        Assert.NotNull(bar.ButtonFor(CommandId.ContentAwareFill)!.CustomIcon);
        Assert.Equal("", bar.MoreButton!.Text);
    }

    [Fact]
    public void TheIconOnlyButtonsMeasureSquare()
    {
        var bar = new ContextBar(new CommandDispatcher(), EditorFeatures.All);

        foreach (var button in new[] { bar.ButtonFor(CommandId.Deselect)!, bar.MoreButton! })
        {
            var size = button.Measure(new Size(int.MaxValue, int.MaxValue));
            Assert.True(size.Width > 0);
            Assert.Equal(size.Height, size.Width);
        }
    }

    [Fact]
    public void UpdateShowsTheBar_PlacedUnderTheSelection()
    {
        var bar = new ContextBar(new CommandDispatcher(), EditorFeatures.All);

        var at = bar.Update(new RectD(100, 100, 200, 100), 800, 600, suppressed: false);

        Assert.True(bar.Root.Visible);
        var size = bar.Root.Measure(new Size(int.MaxValue, int.MaxValue));
        Assert.True(size.Height > 0);
        Assert.Equal(
            ContextBarPlacement.Place(
                new RectD(100, 100, 200, 100),
                size.Width,
                size.Height,
                800,
                600,
                ThemeManager.Current.SpacingSm
            ),
            at
        );
    }

    [Fact]
    public void UpdateHidesTheBar_WithNoSelectionOrWhenSuppressed()
    {
        var bar = new ContextBar(new CommandDispatcher(), EditorFeatures.All);
        bar.Update(new RectD(100, 100, 200, 100), 800, 600, suppressed: false);

        Assert.Null(bar.Update(null, 800, 600, suppressed: false));
        Assert.False(bar.Root.Visible);

        bar.Update(new RectD(100, 100, 200, 100), 800, 600, suppressed: false);
        Assert.Null(bar.Update(new RectD(100, 100, 200, 100), 800, 600, suppressed: true));
        Assert.False(bar.Root.Visible);
    }

    [Fact]
    public void AnActionIsEnabledExactlyWhenItsCommandCanRun()
    {
        bool canInvert = false;
        var commands = new CommandDispatcher();
        commands.Register(CommandId.InvertSelection, () => Task.CompletedTask, () => canInvert);
        commands.Register(CommandId.Deselect, () => Task.CompletedTask);
        var bar = new ContextBar(commands, EditorFeatures.All);

        bar.Update(new RectD(100, 100, 200, 100), 800, 600, suppressed: false);
        Assert.False(bar.ButtonFor(CommandId.InvertSelection)!.Enabled);
        Assert.True(bar.ButtonFor(CommandId.Deselect)!.Enabled);
        Assert.False(bar.ButtonFor(CommandId.Fill)!.Enabled);

        canInvert = true;
        bar.Update(new RectD(100, 100, 200, 100), 800, 600, suppressed: false);
        Assert.True(bar.ButtonFor(CommandId.InvertSelection)!.Enabled);
    }

    [Fact]
    public void ClickingAnActionRunsItsCommand()
    {
        var ran = new List<CommandId>();
        var commands = new CommandDispatcher();
        commands.Register(
            CommandId.Deselect,
            () =>
            {
                ran.Add(CommandId.Deselect);
                return Task.CompletedTask;
            }
        );
        var bar = new ContextBar(commands, EditorFeatures.All);

        bar.ButtonFor(CommandId.Deselect)!.Command!.Execute(null);

        Assert.Equal([CommandId.Deselect], ran);
    }

    [Fact]
    public void ASettingsFileWithoutTheMember_ReadsAsOn()
    {
        Assert.True(JsonSerializer.Deserialize<EditorSettings>("{}")!.ShowContextBar);
        Assert.False(JsonSerializer.Deserialize<EditorSettings>("""{"ShowContextBar":false}""")!.ShowContextBar);
    }

    [Fact]
    public void TheBarIsOnByDefault()
    {
        Assert.True(new InMemoryEditorSettingsStore().Current.ShowContextBar);
        var off = new InMemoryEditorSettingsStore().Current with { ShowContextBar = false };
        Assert.False(off.ShowContextBar);
    }
}
