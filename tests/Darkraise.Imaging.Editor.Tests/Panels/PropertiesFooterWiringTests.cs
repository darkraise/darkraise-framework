using System.Reflection;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

public sealed class PropertiesFooterWiringTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task UntilAsync(Func<bool> condition)
    {
        for (int i = 0; i < 200 && !condition(); i++)
            await Task.Delay(25, Ct);
        Assert.True(condition());
    }

    private static Button? FooterButton(ImageEditorWorkspace workspace, string name) =>
        PropertiesPanelView.FooterButtonsForTest(workspace.Panels.PropertiesHost).SingleOrDefault(b => b.Name == name);

    /// <summary>Adds a Curves layer, which the Layers panel selects, and waits for Properties to show it.</summary>
    private static async Task<(ImageEditorWorkspace Workspace, EditorDocument Document)> CurvesLayerAsync(EditorTestHost h)
    {
        var workspace = h.AddWorkspace();
        var document = await h.OpenAsync(MinimalHostTests.Fixture());
        await AddCurvesAsync(workspace, document);
        return (workspace, document);
    }

    private static async Task AddCurvesAsync(ImageEditorWorkspace workspace, EditorDocument document)
    {
        await workspace.Commands.InvokeAsync(CommandId.NewAdjustmentCurves);
        await UntilAsync(() =>
            document.Surface.Layers.Rows.Any(r => r.Adjustment == AdjustmentKind.Curves)
            && FooterButton(workspace, "Visibility") is { Enabled: true }
        );
    }

    [EditorFact]
    public async Task ForANewAdjustmentLayer_TheFootersLayerButtonsAreLive()
    {
        await using var h = new EditorTestHost();
        var (workspace, _) = await CurvesLayerAsync(h);

        Assert.True(PropertiesPanelView.FooterVisibleForTest(workspace.Panels.PropertiesHost));
        Assert.True(FooterButton(workspace, "Visibility")!.Enabled);
        Assert.True(FooterButton(workspace, "Delete")!.Enabled);
        Assert.True(FooterButton(workspace, "ClipToBelow")!.Enabled);
    }

    [EditorFact]
    public async Task TheVisibilityButton_HidesTheShownLayer()
    {
        await using var h = new EditorTestHost();
        var (workspace, document) = await CurvesLayerAsync(h);
        var curves = document.Surface.Layers.Rows.Single(r => r.Adjustment == AdjustmentKind.Curves).Id;

        FooterButton(workspace, "Visibility")!.Command!.Execute(null);

        await UntilAsync(() => !document.Surface.Layers.Rows.Single(r => r.Id == curves).IsVisible);
        await UntilAsync(() => FooterButton(workspace, "Visibility")!.Icon == IconKind.EyeOff);
    }

    [EditorFact]
    public async Task TheDeleteButton_RemovesTheShownLayer()
    {
        await using var h = new EditorTestHost();
        var (workspace, document) = await CurvesLayerAsync(h);

        FooterButton(workspace, "Delete")!.Command!.Execute(null);

        await UntilAsync(() => document.Surface.Layers.Rows.All(r => r.Adjustment != AdjustmentKind.Curves));
    }

    [EditorFact]
    public async Task WithoutLayerClipping_TheFooterHasNoClipButton()
    {
        await using var h = new EditorTestHost(
            features: EditorFeatures.All & ~(EditorFeatures.LayerClipping & ~EditorFeatures.LayersPanel)
        );
        var (workspace, _) = await CurvesLayerAsync(h);

        Assert.Null(FooterButton(workspace, "ClipToBelow"));
    }

    [EditorFact]
    public async Task AfterADocumentSwitch_TheFooterActsOnTheIncomingDocument()
    {
        await using var h = new EditorTestHost();
        var (workspace, first) = await CurvesLayerAsync(h);
        var second = await h.OpenAsync(MinimalHostTests.Fixture());
        await AddCurvesAsync(workspace, second);

        FooterButton(workspace, "Visibility")!.Command!.Execute(null);

        await UntilAsync(() =>
            second.Surface.Layers.Rows.Single(r => r.Adjustment == AdjustmentKind.Curves) is { IsVisible: false }
        );
        Assert.True(first.Surface.Layers.Rows.Single(r => r.Adjustment == AdjustmentKind.Curves).IsVisible);
    }

    /// <summary>How many Properties panels listen to <paramref name="document"/>'s layer rows. Read off the event's own
    /// delegate, because the Layers panel and the panel summaries listen to the same rows.</summary>
    private static int PropertiesListeners(EditorDocument document)
    {
        var handlers = (Action?)
            typeof(DocumentLayerTreeSource)
                .GetField(nameof(DocumentLayerTreeSource.Changed), BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(document.Surface.Layers);
        return handlers?.GetInvocationList().Count(d => d.Target?.GetType().DeclaringType == typeof(PropertiesPanelView)) ?? 0;
    }

    [EditorFact]
    public async Task TheFooterStopsListeningToTheOutgoingDocument_AndToEveryDocumentOnTeardown()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var first = await h.OpenAsync(MinimalHostTests.Fixture());
        Assert.Equal(1, PropertiesListeners(first));

        var second = await h.OpenAsync(MinimalHostTests.Fixture());

        Assert.Equal(0, PropertiesListeners(first));
        Assert.Equal(1, PropertiesListeners(second));

        workspace.Dispose();

        Assert.Equal(0, PropertiesListeners(second));
    }

    [EditorFact]
    public async Task TheClipButton_ClipsTheShownLayerToTheOneBelow()
    {
        await using var h = new EditorTestHost();
        var (workspace, document) = await CurvesLayerAsync(h);
        var curves = document.Surface.Layers.Rows.Single(r => r.Adjustment == AdjustmentKind.Curves).Id;
        Assert.False(document.Surface.Layers.Rows.Single(r => r.Id == curves).ClipsToBelow);

        FooterButton(workspace, "ClipToBelow")!.Command!.Execute(null);

        await UntilAsync(() => document.Surface.Layers.Rows.Single(r => r.Id == curves).ClipsToBelow);
        await UntilAsync(() => FooterButton(workspace, "ClipToBelow")!.Variant == ButtonVariant.Secondary);
    }
}
