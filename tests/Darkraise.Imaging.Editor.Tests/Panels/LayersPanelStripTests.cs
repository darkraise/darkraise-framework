using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

/// <summary>
/// The opacity and blend controls above the layers tree (FR-UI-05).
///
/// <para><b>Three hazards are what this file is really about</b>, and each of them is a way the panel
/// can look right while quietly being wrong.</para>
///
/// <para><b>1. Engine echo under a live thumb.</b> Every preview revision raises a row refresh, and
/// writing that value back into the slider would snap the thumb out from under the drag that caused
/// it.</para>
///
/// <para><b>2. A keyboard nudge leaking the session.</b> The framework <c>Slider</c> raises
/// <c>ValueChanged</c> for arrow keys and NO drag terminator behind it (Slider.OnKeyDown), so a nudge
/// would open an interactive session that nothing ever closes — holding the document's single
/// interactive slot, and with it every later brush stroke and transform drag, for the rest of the
/// document's life.</para>
///
/// <para><b>3. A selection change mid-drag.</b> The open gesture belongs to the layer it started on,
/// so it must be committed before the strip is repointed.</para>
/// </summary>
[Collection("ThemeManager")]
public sealed class LayersPanelStripTests
{
    [Fact]
    public void TheOpacityLabelKeepsTheStandardGapFromTheBlendList()
    {
        using var h = Build(Row(1u));

        Assert.Equal(ThemeManager.Current.SpacingSm, LayersPanelView.OpacityRowForTest(h.Host).Padding.Left);
    }

    private static LayerRowInfo Row(uint id, float opacity = 1f, BlendMode blend = BlendMode.Normal) =>
        new(new LayerId(id), new LayerId(0u), 0, $"layer {id}", true, opacity, blend, LayerLocks.None, false, false, 0, false);

    private sealed record Harness(
        Panel Host,
        LayersPanelViewModel Model,
        FakeLayerTreeSource Tree,
        FakeLayerScrubPort Scrub,
        IDisposable Attachment
    ) : IDisposable
    {
        public Slider Opacity => LayersPanelView.StripFor(Host).Opacity;
        public ComboBox Blend => LayersPanelView.StripFor(Host).Blend;

        public void Dispose()
        {
            Attachment.Dispose();
            Model.Dispose();
        }
    }

    private static Harness Build(params LayerRowInfo[] rows) => Build(null, rows);

    private static Harness Build(LayerActions? actions, params LayerRowInfo[] rows)
    {
        var tree = new FakeLayerTreeSource();
        var scrub = new FakeLayerScrubPort();
        var model = new LayersPanelViewModel(tree, new FakeLayerEditPort(), null, scrub: scrub);
        var host = new Panel();
        var attachment = LayersPanelView.Attach(host, model, actions);
        tree.Publish([.. rows]);
        return new Harness(host, model, tree, scrub, attachment);
    }

    /// <summary>
    /// The tree must stay a DIRECT child of the host: several GuiVerify checks and app tests reach it
    /// through <c>LayersHost.Children.OfType&lt;LayersTreeView&gt;()</c>, and a wrapper control would
    /// have hidden it from every one of them without failing to compile.
    /// </summary>
    [Fact]
    public void TheTree_StaysADirectChildOfTheHost()
    {
        using var h = Build(Row(1u));

        Assert.Single(h.Host.Children.OfType<LayersTreeView>());
    }

    [Fact]
    public void WithNoSelection_BothControlsAreDisabled()
    {
        using var h = Build(Row(1u));

        Assert.False(h.Opacity.Enabled);
        Assert.False(h.Blend.Enabled);
    }

    [Fact]
    public void SelectingARow_ShowsItsOpacityAndBlend()
    {
        using var h = Build(Row(1u, opacity: 0.4f, blend: BlendMode.Multiply));
        h.Model.Select(new LayerId(1u), additive: false);

        Assert.True(h.Opacity.Enabled);
        Assert.Equal(40d, h.Opacity.Value);
        Assert.Equal(BlendMode.Multiply, Enum.GetValues<BlendMode>()[h.Blend.SelectedIndex]);
    }

    /// <summary>Hazard 2: a value change with no drag under it must not leave a session open.</summary>
    [Fact]
    public async Task AKeyboardNudge_ScrubsAndReleasesInOneGo()
    {
        using var h = Build(Row(1u));
        h.Model.Select(new LayerId(1u), additive: false);

        h.Opacity.Value = 55; // no IsPressed: this is the arrow-key path
        await Task.Yield();

        Assert.Equal(["begin:1", "update:0.55", "commit"], h.Scrub.Log);
        Assert.False(h.Model.IsScrubbingOpacity);
    }

    /// <summary>Hazard 1: the write-back must not fire while the panel is writing values itself.</summary>
    [Fact]
    public void RefreshingTheStrip_DoesNotOpenASession()
    {
        using var h = Build(Row(1u, opacity: 0.25f));
        h.Model.Select(new LayerId(1u), additive: false);
        Assert.Equal(25d, h.Opacity.Value);

        // A neighbour's edit reprojects every row; the strip rewrites its own value from the document.
        h.Tree.Publish([Row(1u, opacity: 0.75f)]);

        Assert.Equal(75d, h.Opacity.Value);
        Assert.Equal(0, h.Scrub.Opened); // the write-back is not a person moving the control
    }

    [Fact]
    public async Task ChangingBlend_WritesThroughToTheSelectedLayer()
    {
        var tree = new FakeLayerTreeSource();
        var edit = new FakeLayerEditPort();
        var model = new LayersPanelViewModel(tree, edit, null, scrub: new FakeLayerScrubPort());
        var host = new Panel();
        using var attachment = LayersPanelView.Attach(host, model);
        tree.Publish([Row(1u)]);
        model.Select(new LayerId(1u), additive: false);

        var blend = LayersPanelView.StripFor(host).Blend;
        blend.SelectedIndex = Array.IndexOf(Enum.GetValues<BlendMode>(), BlendMode.Screen);
        await Task.Yield();

        Assert.Contains("cmd:SetLayerPropertiesCommand", edit.Log);
        model.Dispose();
    }

    /// <summary>
    /// Teardown, which is the one capture-loss case this panel can honestly answer for: the framework
    /// Slider fires neither terminator when a drag is interrupted by capture theft or disposal, and an
    /// abandoned session holds the document's interactive slot forever.
    /// </summary>
    [Fact]
    public async Task DisposingWithALiveScrub_CancelsIt()
    {
        var h = Build(Row(1u));
        h.Model.Select(new LayerId(1u), additive: false);
        await h.Model.ScrubOpacityAsync(30, TestContext.Current.CancellationToken);
        Assert.True(h.Model.IsScrubbingOpacity);

        h.Attachment.Dispose();
        await Task.Yield();

        Assert.Contains("cancel", h.Scrub.Log);
        h.Model.Dispose();
    }

    /// <summary>Hazard 3: the gesture belongs to the layer it started on.</summary>
    [Fact]
    public async Task ChangingSelectionMidDrag_CommitsToTheLayerBeingDragged()
    {
        using var h = Build(Row(2u), Row(1u));
        h.Model.Select(new LayerId(2u), additive: false);
        await h.Model.ScrubOpacityAsync(30, TestContext.Current.CancellationToken);
        Assert.True(h.Model.IsScrubbingOpacity);

        h.Model.Select(new LayerId(1u), additive: false);
        await Task.Yield();

        Assert.Equal(["begin:2", "update:0.30", "commit"], h.Scrub.Log);
        Assert.False(h.Model.IsScrubbingOpacity);
    }

    [Fact]
    public void TheStripPutsBlendAndALabelledOpacityOnOneRow()
    {
        using var h = Build(Row(1u));
        var row = LayersPanelView.OpacityRowForTest(h.Host);
        Assert.Same(h.Opacity, row.Control);
        Assert.Equal("100%", row.Value!.Text);
    }

    [Fact]
    public async Task ATypedOpacityIsOneScrubAndOneCommit()
    {
        using var h = Build(Row(1u));
        h.Model.Select(new LayerId(1u), additive: false);
        var field = LayersPanelView.OpacityRowForTest(h.Host).Value!;

        field.SetTextForHostTest("40%");
        field.BlurForHostTest();
        await Task.Yield();

        Assert.Equal(["begin:1", "update:0.40", "commit"], h.Scrub.Log);
    }

    [Fact]
    public void TheFooterRunsTheLayerCommandsAndGreysWithThem()
    {
        var invoked = new List<CommandId>();
        var enabled = new HashSet<CommandId> { CommandId.NewLayer };
        using var h = Build(new LayerActions(invoked.Add, enabled.Contains), Row(1u));

        var buttons = LayersPanelView.FooterButtonsForTest(h.Host);
        Assert.Equal(5, buttons.Count);
        Assert.True(buttons[0].Enabled); // New Layer
        Assert.False(buttons[4].Enabled); // Delete
        buttons[0].Command!.Execute(null);
        Assert.Equal([CommandId.NewLayer], invoked);
    }

    [Fact]
    public void WithoutActionsThereIsNoFooter()
    {
        using var h = Build(Row(1u));
        Assert.Empty(LayersPanelView.FooterButtonsForTest(h.Host));
    }

    private static string[] ContextRows(Harness h)
    {
        var tree = h.Host.Children.OfType<LayersTreeView>().Single();
        return [.. tree.NodeContextMenu!(tree.Nodes[0])!.Items.Select(i => i.IsSeparator ? "-" : i.Text)];
    }

    [Fact]
    public void WithOnlyTheLayersPanelCommands_TheFooterAndTheContextMenuLeaveTheRestOut()
    {
        var available = new HashSet<CommandId> { CommandId.NewLayer, CommandId.DuplicateLayer, CommandId.DeleteLayer };
        using var h = Build(new LayerActions(_ => { }, _ => true, available.Contains), Row(1u));

        Assert.Equal(2, LayersPanelView.FooterButtonsForTest(h.Host).Count);
        Assert.Equal(["New Layer", "Duplicate Layer", "-", "Rename…", "-", "Delete Layer"], ContextRows(h));
    }

    [Fact]
    public void WithTheMaskCommands_TheirButtonAndRowsJoin_AndTheGroupRowsStayOut()
    {
        var available = new HashSet<CommandId>
        {
            CommandId.NewLayer,
            CommandId.DuplicateLayer,
            CommandId.DeleteLayer,
            CommandId.AddLayerMaskRevealAll,
            CommandId.ToggleLayerMaskEnabled,
            CommandId.DeleteLayerMask,
        };
        using var h = Build(new LayerActions(_ => { }, _ => true, available.Contains), Row(1u));

        Assert.Equal(3, LayersPanelView.FooterButtonsForTest(h.Host).Count);
        Assert.Equal(
            [
                "New Layer",
                "Duplicate Layer",
                "-",
                "Rename…",
                "-",
                "Add Layer Mask",
                "Enable Layer Mask",
                "Delete Layer Mask",
                "-",
                "Delete Layer",
            ],
            ContextRows(h)
        );
    }

    [Fact]
    public void WithTheGroupAndClipCommands_TheirRowsShareOneSeparatorBlock()
    {
        var available = new HashSet<CommandId>
        {
            CommandId.NewLayer,
            CommandId.DuplicateLayer,
            CommandId.DeleteLayer,
            CommandId.GroupLayers,
            CommandId.UngroupLayers,
            CommandId.ClipToBelow,
        };
        using var h = Build(new LayerActions(_ => { }, _ => true, available.Contains), Row(1u));

        Assert.Equal(3, LayersPanelView.FooterButtonsForTest(h.Host).Count);
        Assert.Equal(
            [
                "New Layer",
                "Duplicate Layer",
                "-",
                "Rename…",
                "-",
                "Group Layers",
                "Ungroup Layers",
                "Clip to Layer Below",
                "-",
                "Delete Layer",
            ],
            ContextRows(h)
        );
    }
}
