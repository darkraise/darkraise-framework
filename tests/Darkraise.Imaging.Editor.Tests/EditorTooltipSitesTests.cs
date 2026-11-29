using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tests.Tools;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>Spec §8.2: rail tools, panel footers, strip toggles and the capsule carry rich tooltips.</summary>
[Collection("ThemeManager")]
public sealed class EditorTooltipSitesTests
{
    public EditorTooltipSitesTests() => ThemeInitializer.Initialize();

    private static IEnumerable<Control> Descendants(Control control)
    {
        yield return control;
        if (control is ContainerControl container)
            foreach (var child in container.Children)
            foreach (var found in Descendants(child))
                yield return found;
    }

    private static HashSet<string> RichTitles(Control root) =>
        [
            .. Descendants(root)
                .OfType<Button>()
                .Select(EditorTooltips.For)
                .Where(tip => tip?.Tooltip.Content is not null)
                .Select(tip => tip!.Title),
        ];

    private static ToolManager NewManager()
    {
        var manager = new ToolManager(new CommandDispatcher(), ToolContextTests.EmptyContext());
        manager.Attach();
        return manager;
    }

    [EditorFact]
    public void EveryRailSlotNamesItsToolInARichTooltip()
    {
        var manager = NewManager();
        var rail = ToolRailView.Build(manager);

        foreach (var group in manager.Rail)
        {
            var tip = EditorTooltips.For(rail.Slots[group.Key])!;
            Assert.NotNull(tip.Tooltip.Content);
            Assert.Equal(ToolRailView.ToolNameFor(manager.CurrentInGroup(group.Key)), tip.Title);
            Assert.Equal(group.Key, tip.Chord);
            Assert.Same(tip.Tooltip, rail.Tooltips[group.Key]);
        }
    }

    [EditorFact]
    public void ChoosingAVariant_RetargetsTheSlotsRichTooltip()
    {
        var manager = NewManager();
        var rail = ToolRailView.Build(manager);
        var group = manager.Rail.Single(g => g.Variants.Contains(ToolId.MarqueeEllipse));
        var before = rail.Tooltips[group.Key];

        manager.Select(ToolId.MarqueeEllipse);

        Assert.Null(before.Target);
        Assert.NotSame(before, rail.Tooltips[group.Key]);
        Assert.Equal("Elliptical Marquee", EditorTooltips.For(rail.Slots[group.Key])!.Title);
    }

    [EditorFact]
    public void TheCloneStampSlotCarriesADrawing()
    {
        var manager = NewManager();
        var rail = ToolRailView.Build(manager);
        var group = manager.Rail.Single(g => g.Variants.Contains(ToolId.Clone));

        Assert.True(EditorTooltips.For(rail.Slots[group.Key])!.HasIllustration);
    }

    [EditorFact]
    public void TheLayersFooterButtonsCarryRichTooltips()
    {
        var tree = new FakeLayerTreeSource();
        using var model = new LayersPanelViewModel(tree, new FakeLayerEditPort(), null, scrub: new FakeLayerScrubPort());
        var host = new Panel();
        using var attachment = LayersPanelView.Attach(host, model, new LayerActions(_ => { }, _ => true));
        tree.Publish([
            new LayerRowInfo(
                new LayerId(1),
                new LayerId(0),
                0,
                "layer 1",
                true,
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                false,
                false,
                0,
                false
            ),
        ]);

        var buttons = LayersPanelView.FooterButtonsForTest(host);

        Assert.NotEmpty(buttons);
        Assert.All(buttons, button => Assert.NotNull(EditorTooltips.For(button)?.Tooltip.Content));
        var newLayer = EditorTooltips.For(buttons[0])!;
        Assert.Equal("New Layer", newLayer.Title);
        Assert.Equal("Ctrl+Shift+N", newLayer.Chord);
        Assert.Contains("New Adjustment Layer", RichTitles(host));
        Assert.Contains("Delete Layer", RichTitles(host));
    }

    [EditorFact]
    public void TheCurvesFooterButtonsCarryRichTooltips()
    {
        var model = new PropertiesPanelViewModel(new FakeScrubPort(), new FakeHistogramPort());
        var host = new Panel();
        PropertiesPanelView.Attach(host, model);

        model.Select(new LayerId(4), AdjustmentKind.Curves, AdjustmentDefaults.For(AdjustmentKind.Curves));

        Assert.Superset(new HashSet<string> { "Clip to Layer Below", "Visibility", "Reset", "Delete Layer" }, RichTitles(host));
    }

    [EditorFact]
    public void TheContextBarsActionsCarryRichTooltips_AndContentAwareFillADrawing()
    {
        var bar = new ContextBar(new CommandDispatcher(), EditorFeatures.All);

        Assert.All(bar.Built, id => Assert.NotNull(EditorTooltips.For(bar.ButtonFor(id)!)?.Tooltip.Content));
        Assert.True(EditorTooltips.For(bar.ButtonFor(CommandId.ContentAwareFill)!)!.HasIllustration);
        var deselect = EditorTooltips.For(bar.ButtonFor(CommandId.Deselect)!)!;
        Assert.Equal("Deselect", deselect.Title);
        Assert.Equal("Ctrl+D", deselect.Chord);
        Assert.NotNull(EditorTooltips.For(bar.MoreButton!));
    }

    [EditorFact]
    public async Task EveryButtonOnTheCanvasOverlay_ButTheProgressCapsulesCancel_CarriesARichTooltip()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        h.Documents.Add(
            new EditorDocument(new FakeDocumentSurface { CanvasSize = new SizeI(800, 600) }, "a.png", post: action => action())
        );

        var buttons = workspace
            .CanvasHost.Overlay.Children.Where(child => child is not OperationProgressOverlay)
            .SelectMany(Descendants)
            .OfType<Button>()
            .ToArray();

        Assert.NotEmpty(buttons);
        Assert.All(buttons, button => Assert.NotNull(EditorTooltips.For(button)?.Tooltip.Content));
        Assert.Superset(
            new HashSet<string> { "Zoom in", "Zoom out", "Fit on screen", "Actual pixels" },
            RichTitles(workspace.CanvasHost.Overlay)
        );
    }

    [EditorFact]
    public async Task TheStripsLayoutButtonCarriesARichTooltip()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        Assert.Contains("Panel layouts", RichTitles(workspace.Options.Root));
    }

    [EditorFact]
    public async Task TheDevelopStripsTogglesCarryRichTooltips()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        await h.OpenAsync(MinimalHostTests.Fixture());

        await workspace.Commands.InvokeAsync(CommandId.EnterDevelop);
        await workspace.DevelopSessions.DrainForTest();

        Assert.Superset(
            new HashSet<string> { ToolOptionsBarView.DevelopResetText, ToolOptionsBarView.DevelopCommitText },
            RichTitles(workspace.Options.Root)
        );
    }
}
