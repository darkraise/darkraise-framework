using System.Reflection;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Controls;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

[Collection("ThemeManager")]
public sealed class AdjustmentsPanelViewTests
{
    public AdjustmentsPanelViewTests() => ThemeInitializer.Initialize();

    [EditorFact]
    public void EveryTileRestsWithAHairlineBorder()
    {
        var host = new Panel();

        using var attachment = AdjustmentsPanelView.Attach(host, new CommandDispatcher());

        foreach (var kind in AdjustmentDefaults.Tier1)
        {
            var style = AdjustmentsPanelView.TileForTest(host, kind).StyleForTest();
            Assert.Equal(ThemeManager.Current.Border, style.BorderColor);
            Assert.Equal(1f, style.BorderWidth);
        }
    }

    [EditorFact]
    public void BuildsOneButtonPerTier1Kind()
    {
        var host = new Panel();
        var dispatcher = new CommandDispatcher();

        using var attachment = AdjustmentsPanelView.Attach(host, dispatcher);

        var buttons = AdjustmentsPanelView.ButtonsForTest(host);
        Assert.Equal(AdjustmentDefaults.Tier1.Length, buttons.Count);
    }

    /// <summary>
    /// The panel must route through the dispatcher rather than calling the coordinator directly: routing
    /// around it would give creation a second path with its own placement and selection behaviour, which
    /// is exactly the drift the shared command id exists to prevent.
    /// </summary>
    [EditorFact]
    public async Task ClickingAButtonInvokesThatKindsCommandId()
    {
        var host = new Panel();
        var dispatcher = new CommandDispatcher();
        var invoked = new List<CommandId>();
        foreach (var kind in AdjustmentDefaults.Tier1)
        {
            var id = AdjustmentCoordinator.CommandFor(kind);
            dispatcher.Register(
                id,
                () =>
                {
                    invoked.Add(id);
                    return Task.CompletedTask;
                }
            );
        }
        using var attachment = AdjustmentsPanelView.Attach(host, dispatcher);

        var curvesButton = Assert.Single(
            AdjustmentsPanelView.ButtonsForTest(host),
            b => b.Name == AdjustmentKind.Curves.ToString()
        );
        curvesButton.Command?.Execute(null);
        await Task.Yield();

        Assert.Equal([AdjustmentCoordinator.CommandFor(AdjustmentKind.Curves)], invoked);
    }

    [EditorFact]
    public void EveryTileShowsItsKindsGlyphOverItsLabel()
    {
        var host = new Panel();

        using var attachment = AdjustmentsPanelView.Attach(host, new CommandDispatcher());

        var tiles = AdjustmentsPanelView.ButtonsForTest(host);
        Assert.Equal(AdjustmentDefaults.Tier1.Length, tiles.Count);
        for (int i = 0; i < tiles.Count; i++)
        {
            var kind = AdjustmentDefaults.Tier1[i];
            Assert.Equal(kind.ToString(), tiles[i].Name);
            Assert.Equal(AdjustmentsPanelView.TileLabelFor(kind), tiles[i].Text);
            Assert.Same(EditorGlyphs.For(kind), tiles[i].CustomIcon);
            Assert.Equal(Button.IconPlacement.Above, tiles[i].IconPosition);
        }
    }

    [EditorFact]
    public void TheLongNamesAreShortened_AndTheRestAreTheKindsNames()
    {
        Assert.Equal("Hue/Sat", AdjustmentsPanelView.TileLabelFor(AdjustmentKind.HueSaturation));
        Assert.Equal("Brightness", AdjustmentsPanelView.TileLabelFor(AdjustmentKind.BrightnessContrast));
        Assert.Equal("Balance", AdjustmentsPanelView.TileLabelFor(AdjustmentKind.ColorBalance));
        Assert.Equal("B&W", AdjustmentsPanelView.TileLabelFor(AdjustmentKind.BlackAndWhite));
        Assert.Equal("Curves", AdjustmentsPanelView.TileLabelFor(AdjustmentKind.Curves));
    }

    [EditorFact]
    public void AtTheNarrowestColumn_TheTilesFillThreeEqualColumnsOfTheTileHeight()
    {
        var host = new Panel();
        using var attachment = AdjustmentsPanelView.Attach(host, new CommandDispatcher());
        var tiles = AdjustmentsPanelView.ButtonsForTest(host);
        var grid = Descendants(host).OfType<UniformGrid>().Single();

        var desired = grid.Measure(new Size(PanelRegionView.MinExtentPx, int.MaxValue));
        grid.Layout!.Arrange(grid.Children, new Rectangle(0, 0, PanelRegionView.MinExtentPx, desired.Height), grid.Padding);

        Assert.Equal(3, tiles.Select(t => t.X).Distinct().Count());
        Assert.Single(tiles.Select(t => t.Width).Distinct());
        Assert.All(tiles, t => Assert.Equal(EditorMetrics.AdjustmentTileHeight, t.Height));
    }

    [EditorFact]
    public void EveryTileCarriesATooltipWithItsKindsFullName()
    {
        var host = new Panel();
        using var attachment = AdjustmentsPanelView.Attach(host, new CommandDispatcher());

        var tooltips = AdjustmentsPanelView.TooltipsForTest(attachment);

        Assert.Equal(AdjustmentDefaults.Tier1.Length, tooltips.Count);
        foreach (var kind in AdjustmentDefaults.Tier1)
        {
            var tile = AdjustmentsPanelView.TileForTest(host, kind);
            var tip = Assert.Single(tooltips, t => ReferenceEquals(t.Target, tile));
            Assert.Equal(AdjustmentDefaults.NameFor(kind), tip.Text);
        }
        Assert.Equal("Hue/Saturation", tooltips.Single(t => t.Target!.Name == nameof(AdjustmentKind.HueSaturation)).Text);
        Assert.Equal("Black & White", tooltips.Single(t => t.Target!.Name == nameof(AdjustmentKind.BlackAndWhite)).Text);
    }

    [EditorFact]
    public void InATallerGrid_TheTilesKeepTheTileHeight()
    {
        var host = new Panel();
        using var attachment = AdjustmentsPanelView.Attach(host, new CommandDispatcher());
        var tiles = AdjustmentsPanelView.ButtonsForTest(host);
        var grid = Descendants(host).OfType<UniformGrid>().Single();

        grid.Layout!.Arrange(grid.Children, new Rectangle(0, 0, PanelRegionView.MinExtentPx, 400), grid.Padding);

        Assert.All(tiles, t => Assert.Equal(EditorMetrics.AdjustmentTileHeight, t.Height));
        Assert.Equal(3, tiles.Select(t => t.Y).Distinct().Count());
    }

    private static ThumbnailBitmap Source() =>
        new()
        {
            Width = 4,
            Height = 3,
            Bgra = Enumerable.Range(0, 12).SelectMany(i => new byte[] { (byte)(i * 20), 80, 160, 255 }).ToArray(),
            HasContent = true,
        };

    private static (
        Panel Host,
        IDisposable Attachment,
        List<(AdjustmentKind Kind, AdjustmentPreset Preset)> Applied
    ) AttachWithPresets(Func<int, CancellationToken, Task<ThumbnailBitmap?>>? source = null, CommandDispatcher? dispatcher = null)
    {
        var host = new Panel();
        var applied = new List<(AdjustmentKind, AdjustmentPreset)>();
        var attachment = AdjustmentsPanelView.Attach(
            host,
            dispatcher ?? new CommandDispatcher(),
            new AdjustmentPresetActions(
                source ?? ((_, _) => Task.FromResult<ThumbnailBitmap?>(Source())),
                (kind, preset) =>
                {
                    applied.Add((kind, preset));
                    return Task.CompletedTask;
                }
            )
        );
        return (host, attachment, applied);
    }

    [EditorFact]
    public async Task ThePresetRow_OpensUnderTheTiles_InAHostWithoutALayout()
    {
        var (host, attachment, _) = AttachWithPresets();
        using var handle = attachment;
        AdjustmentsPanelView.TileForTest(host, AdjustmentKind.Exposure).RightClickForTest();
        await AdjustmentsPanelView.PresetLoadForTest(attachment);

        // What a layout-less Panel does in a realized window: every child fills it; containers then run their own layout.
        foreach (var child in host.Children)
        {
            child.X = 0;
            child.Y = 0;
            child.Width = 280;
            child.Height = 400;
        }
        ArrangeNested(host);

        var grid = Descendants(host).OfType<UniformGrid>().Single();
        var row = Descendants(host).OfType<WrapPanel>().Single(w => w.Name == "PresetRow");
        Assert.True(TopWithin(host, row) >= TopWithin(host, grid) + grid.Height, "the preset row overlaps the tiles");
    }

    private static void ArrangeNested(ContainerControl container)
    {
        foreach (var child in container.Children.OfType<ContainerControl>())
        {
            child.Layout?.Arrange(child.Children, new Rectangle(0, 0, child.Width, child.Height), child.Padding);
            ArrangeNested(child);
        }
    }

    private static IEnumerable<Control> Descendants(ContainerControl root) =>
        root.Children.SelectMany(c => c is ContainerControl inner ? Descendants(inner).Prepend(c) : [c]);

    private static int TopWithin(Control ancestor, Control control)
    {
        int top = 0;
        for (var c = control; !ReferenceEquals(c, ancestor); c = c.Parent!)
            top += c.Y;
        return top;
    }

    [EditorFact]
    public async Task RightClickingATile_ShowsThatKindsPresetsWithThumbnails()
    {
        var (host, attachment, _) = AttachWithPresets();
        using var handle = attachment;
        Assert.False(AdjustmentsPanelView.PresetRowVisibleForTest(host));

        AdjustmentsPanelView.TileForTest(host, AdjustmentKind.Exposure).RightClickForTest();
        await AdjustmentsPanelView.PresetLoadForTest(attachment);

        Assert.True(AdjustmentsPanelView.PresetRowVisibleForTest(host));
        var tiles = AdjustmentsPanelView.PresetTilesForTest(host);
        var presets = AdjustmentDefaults.PresetsFor(AdjustmentKind.Exposure);
        Assert.Equal(presets.Select(p => p.Name), tiles.Select(t => t.Caption));
        Assert.All(tiles, t => Assert.True(t.HasPictureForTest));
        Assert.Equal(
            AdjustmentPresetThumbnails.Render(Source(), presets[1].Parameters).Bgra.ToArray(),
            tiles[1].Thumbnail!.Bgra.ToArray()
        );
        Assert.All(tiles, t => Assert.Equal(EditorMetrics.PresetTileSmallW, t.Width));
    }

    [EditorFact]
    public async Task InTheRealWorkspace_RightClickingATile_RendersEveryPresetPreview()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        await h.OpenAsync(MinimalHostTests.Fixture());
        await workspace.Commands.InvokeAsync(CommandId.NewLayer);
        var host = workspace.Panels.AdjustmentsHost;

        AdjustmentsPanelView.TileForTest(host, AdjustmentKind.Exposure).RightClickForTest();

        var tiles = AdjustmentsPanelView.PresetTilesForTest(host);
        Assert.NotEmpty(tiles);
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline && tiles.Any(t => t.Thumbnail is null))
            await Task.Delay(25, TestContext.Current.CancellationToken);

        Assert.All(tiles, t => Assert.NotNull(t.Thumbnail));
        Assert.All(tiles, t => Assert.True(t.HasPictureForTest));
        Assert.All(tiles, t => Assert.Contains(t.Thumbnail!.Bgra.ToArray().Where((_, i) => i % 4 == 3), a => a > 0));
        Assert.Empty(h.Errors);
    }

    [EditorFact]
    public async Task ARightReleaseOutsideATile_ShowsNoPresets()
    {
        var (host, attachment, _) = AttachWithPresets();
        using var handle = attachment;

        AdjustmentsPanelView.TileForTest(host, AdjustmentKind.Exposure).RightReleaseOutsideForTest();
        await AdjustmentsPanelView.PresetLoadForTest(attachment);

        Assert.False(AdjustmentsPanelView.PresetRowVisibleForTest(host));

        // Positive control: the outside release left the tile able to raise a right click.
        AdjustmentsPanelView.TileForTest(host, AdjustmentKind.Exposure).RightClickForTest();
        await AdjustmentsPanelView.PresetLoadForTest(attachment);

        Assert.True(AdjustmentsPanelView.PresetRowVisibleForTest(host));
    }

    [EditorFact]
    public async Task RightClickingAnotherTile_ReplacesTheRowWithThatKindsPresets()
    {
        var (host, attachment, _) = AttachWithPresets();
        using var handle = attachment;
        AdjustmentsPanelView.TileForTest(host, AdjustmentKind.Exposure).RightClickForTest();
        await AdjustmentsPanelView.PresetLoadForTest(attachment);

        AdjustmentsPanelView.TileForTest(host, AdjustmentKind.Invert).RightClickForTest();
        await AdjustmentsPanelView.PresetLoadForTest(attachment);

        var tile = Assert.Single(AdjustmentsPanelView.PresetTilesForTest(host));
        Assert.Equal("Default", tile.Caption);
        Assert.Equal("Default", Assert.Single(AdjustmentsPanelView.PresetTooltipsForTest(attachment)).Text);
    }

    [EditorFact]
    public async Task EveryPresetTileCarriesATooltipWithThePresetsFullName()
    {
        var (host, attachment, _) = AttachWithPresets();
        using var handle = attachment;

        AdjustmentsPanelView.TileForTest(host, AdjustmentKind.BrightnessContrast).RightClickForTest();
        await AdjustmentsPanelView.PresetLoadForTest(attachment);

        var tiles = AdjustmentsPanelView.PresetTilesForTest(host);
        var tooltips = AdjustmentsPanelView.PresetTooltipsForTest(attachment);
        Assert.Equal(tiles.Count, tooltips.Count);
        foreach (var tile in tiles)
            Assert.Equal(tile.Caption, Assert.Single(tooltips, t => ReferenceEquals(t.Target, tile)).Text);
        Assert.Contains(tooltips, t => t.Text == "More Contrast");
    }

    [EditorFact]
    public async Task EscapeFromTheTileThatOpenedTheRow_ClosesIt()
    {
        var (host, attachment, _) = AttachWithPresets();
        using var handle = attachment;
        var opener = AdjustmentsPanelView.TileForTest(host, AdjustmentKind.BrightnessContrast);
        opener.RightClickForTest();
        await AdjustmentsPanelView.PresetLoadForTest(attachment);

        Assert.True(BubbleEscape(opener));

        Assert.False(AdjustmentsPanelView.PresetRowVisibleForTest(host));
    }

    [EditorFact]
    public async Task EscapeFromAPresetTile_ClosesTheRow()
    {
        var (host, attachment, _) = AttachWithPresets();
        using var handle = attachment;
        AdjustmentsPanelView.TileForTest(host, AdjustmentKind.Exposure).RightClickForTest();
        await AdjustmentsPanelView.PresetLoadForTest(attachment);

        Assert.True(BubbleEscape(AdjustmentsPanelView.PresetTilesForTest(host)[1]));

        Assert.False(AdjustmentsPanelView.PresetRowVisibleForTest(host));
    }

    [EditorFact]
    public void EscapeWithTheRowClosed_IsLeftForOthers()
    {
        var (host, attachment, _) = AttachWithPresets();
        using var handle = attachment;

        Assert.False(BubbleEscape(AdjustmentsPanelView.TileForTest(host, AdjustmentKind.Exposure)));
    }

    // The router's own ancestor walk, which an unclaimed Escape takes from the focused control.
    private static bool BubbleEscape(Control focused) =>
        (bool)
            typeof(Control)
                .Assembly.GetType("Darkraise.Win32UI.Core.InputRouter", throwOnError: true)!
                .GetMethod("BubbleKeyDown", BindingFlags.Static | BindingFlags.NonPublic)!
                .Invoke(null, [focused, 0x1B])!;

    [EditorFact]
    public async Task ThePictureIsAskedForAtTheRenderSize()
    {
        int asked = 0;
        var (host, attachment, _) = AttachWithPresets(
            (size, _) =>
            {
                asked = size;
                return Task.FromResult<ThumbnailBitmap?>(Source());
            }
        );
        using var handle = attachment;

        AdjustmentsPanelView.TileForTest(host, AdjustmentKind.Curves).RightClickForTest();
        await AdjustmentsPanelView.PresetLoadForTest(attachment);

        Assert.Equal(EditorMetrics.PresetThumbRender, asked);
    }

    /// <summary>A held press opens the row and swallows the click its release would otherwise deliver;
    /// the next ordinary click is a click again.</summary>
    [EditorFact]
    public async Task LongPressingATile_ShowsThePresets_AndDoesNotAlsoCreateTheLayer()
    {
        var dispatcher = new CommandDispatcher();
        int created = 0;
        dispatcher.Register(
            AdjustmentCoordinator.CommandFor(AdjustmentKind.Levels),
            () =>
            {
                created++;
                return Task.CompletedTask;
            }
        );
        var (host, attachment, _) = AttachWithPresets(dispatcher: dispatcher);
        using var handle = attachment;
        var tile = AdjustmentsPanelView.TileForTest(host, AdjustmentKind.Levels);

        tile.PressForTest();
        tile.AdvancePressForTest(AdjustmentsPanelView.LongPressMs);
        tile.ReleaseForTest();
        tile.ClickForTest();
        await AdjustmentsPanelView.PresetLoadForTest(attachment);

        Assert.True(AdjustmentsPanelView.PresetRowVisibleForTest(host));
        Assert.Equal(0, created);

        tile.ClickForTest();
        await Task.Yield();
        Assert.Equal(1, created);
    }

    [EditorFact]
    public async Task ALongPressReleasedOffTheTile_LeavesTheNextKeyboardActivationAlone()
    {
        var dispatcher = new CommandDispatcher();
        int created = 0;
        dispatcher.Register(
            AdjustmentCoordinator.CommandFor(AdjustmentKind.Levels),
            () =>
            {
                created++;
                return Task.CompletedTask;
            }
        );
        var (host, attachment, _) = AttachWithPresets(dispatcher: dispatcher);
        using var handle = attachment;
        var tile = AdjustmentsPanelView.TileForTest(host, AdjustmentKind.Levels);

        tile.PressForTest();
        tile.AdvancePressForTest(AdjustmentsPanelView.LongPressMs);
        tile.ReleaseOutsideForTest();
        await AdjustmentsPanelView.PresetLoadForTest(attachment);

        tile.ClickForTest();
        await Task.Yield();

        Assert.Equal(1, created);
    }

    [EditorFact]
    public void AShortPressDoesNotOpenTheRow()
    {
        var (host, attachment, _) = AttachWithPresets();
        using var handle = attachment;
        var tile = AdjustmentsPanelView.TileForTest(host, AdjustmentKind.Levels);

        tile.PressForTest();
        tile.AdvancePressForTest(AdjustmentsPanelView.LongPressMs - 1);
        tile.ReleaseForTest();

        Assert.False(AdjustmentsPanelView.PresetRowVisibleForTest(host));
    }

    [EditorFact]
    public void AReleasedPressDoesNotCountTowardsLaterTicks()
    {
        var (host, attachment, _) = AttachWithPresets();
        using var handle = attachment;
        var tile = AdjustmentsPanelView.TileForTest(host, AdjustmentKind.Levels);

        tile.PressForTest();
        tile.AdvancePressForTest(AdjustmentsPanelView.LongPressMs - 1);
        tile.ReleaseForTest();
        tile.AdvancePressForTest(AdjustmentsPanelView.LongPressMs);

        Assert.False(AdjustmentsPanelView.PresetRowVisibleForTest(host));
    }

    [EditorFact]
    public void LosingTheMouseCaptureEndsThePress()
    {
        var (host, attachment, _) = AttachWithPresets();
        using var handle = attachment;
        var tile = AdjustmentsPanelView.TileForTest(host, AdjustmentKind.Levels);

        tile.PressForTest();
        tile.CaptureLostForTest();
        tile.AdvancePressForTest(AdjustmentsPanelView.LongPressMs);

        Assert.False(AdjustmentsPanelView.PresetRowVisibleForTest(host));
    }

    [EditorFact]
    public async Task ClickingAPreset_AppliesItAndClosesTheRow()
    {
        var (host, attachment, applied) = AttachWithPresets();
        using var handle = attachment;
        AdjustmentsPanelView.TileForTest(host, AdjustmentKind.Vibrance).RightClickForTest();
        await AdjustmentsPanelView.PresetLoadForTest(attachment);

        AdjustmentsPanelView.PresetTilesForTest(host)[2].ClickForTest();

        var (kind, preset) = Assert.Single(applied);
        Assert.Equal(AdjustmentKind.Vibrance, kind);
        Assert.Equal(AdjustmentDefaults.PresetsFor(AdjustmentKind.Vibrance)[2], preset);
        Assert.False(AdjustmentsPanelView.PresetRowVisibleForTest(host));
    }

    [EditorFact]
    public async Task AFaultingPresetApply_IsReportedWithItsKind()
    {
        var host = new Panel();
        var faults = new List<(AdjustmentKind Kind, Exception Error)>();
        using var attachment = AdjustmentsPanelView.Attach(
            host,
            new CommandDispatcher(),
            new AdjustmentPresetActions(
                (_, _) => Task.FromResult<ThumbnailBitmap?>(Source()),
                (_, _) => Task.FromException(new InvalidOperationException("boom")),
                OnFault: (kind, ex) => faults.Add((kind, ex))
            )
        );
        AdjustmentsPanelView.TileForTest(host, AdjustmentKind.Vibrance).RightClickForTest();
        await AdjustmentsPanelView.PresetLoadForTest(attachment);

        AdjustmentsPanelView.PresetTilesForTest(host)[1].ClickForTest();
        await AdjustmentsPanelView.PresetApplyForTest(attachment);

        var (kind, error) = Assert.Single(faults);
        Assert.Equal(AdjustmentKind.Vibrance, kind);
        Assert.Equal("boom", error.Message);
        Assert.False(AdjustmentsPanelView.PresetRowVisibleForTest(host));
    }

    [EditorFact]
    public async Task WithNoPicture_ThePresetsStillShowByName()
    {
        var (host, attachment, _) = AttachWithPresets((_, _) => Task.FromResult<ThumbnailBitmap?>(null));
        using var handle = attachment;

        AdjustmentsPanelView.TileForTest(host, AdjustmentKind.Invert).RightClickForTest();
        await AdjustmentsPanelView.PresetLoadForTest(attachment);

        var tile = Assert.Single(AdjustmentsPanelView.PresetTilesForTest(host));
        Assert.Equal("Default", tile.Caption);
        Assert.False(tile.HasPictureForTest);
    }

    [EditorFact]
    public void WithoutPresetActions_ARightClickShowsNothing()
    {
        var host = new Panel();
        using var attachment = AdjustmentsPanelView.Attach(host, new CommandDispatcher());

        AdjustmentsPanelView.TileForTest(host, AdjustmentKind.Exposure).RightClickForTest();

        Assert.False(AdjustmentsPanelView.PresetRowVisibleForTest(host));
    }

    [EditorFact]
    public async Task DisposingCancelsAPictureStillLoading()
    {
        var started = new TaskCompletionSource<CancellationToken>();
        var (host, attachment, _) = AttachWithPresets(
            async (_, ct) =>
            {
                started.SetResult(ct);
                await Task.Delay(Timeout.Infinite, ct);
                return null;
            }
        );
        AdjustmentsPanelView.TileForTest(host, AdjustmentKind.Exposure).RightClickForTest();
        var token = await started.Task;

        attachment.Dispose();

        Assert.True(token.IsCancellationRequested);
    }

    [EditorFact]
    public void AfterDisposing_TheTilesNoLongerAskForPresets()
    {
        int asked = 0;
        var (host, attachment, _) = AttachWithPresets(
            (_, _) =>
            {
                asked++;
                return Task.FromResult<ThumbnailBitmap?>(Source());
            }
        );
        var tile = AdjustmentsPanelView.TileForTest(host, AdjustmentKind.Exposure);

        attachment.Dispose();
        tile.RightClickForTest();

        Assert.Equal(0, asked);
    }

    [EditorFact]
    public void DisposingTakesThePanelOutOfItsHost()
    {
        var (host, attachment, _) = AttachWithPresets();
        Assert.Single(host.Children);

        attachment.Dispose();

        Assert.Empty(host.Children);
    }

    [EditorFact]
    public async Task InAWorkspace_ChoosingAPreset_AddsThatKindWithThePresetsParameters()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var document = await h.OpenAsync(MinimalHostTests.Fixture());
        var host = workspace.Panels.AdjustmentsHost;

        AdjustmentsPanelView.TileForTest(host, AdjustmentKind.Exposure).RightClickForTest();
        var tiles = AdjustmentsPanelView.PresetTilesForTest(host);
        for (int i = 0; i < 500 && !tiles.All(t => t.HasPictureForTest); i++)
            await Task.Delay(10, ct);
        Assert.All(tiles, t => Assert.True(t.HasPictureForTest));

        var preset = AdjustmentDefaults.PresetsFor(AdjustmentKind.Exposure)[1];
        tiles[1].ClickForTest();
        // The create's continuation, which selects the new layer and so rebuilds the Properties form, resumes on this
        // test's UI thread while it awaits; awaiting the apply is the deterministic wait for that rebuild, teardown included.
        await workspace.AdjustmentPresetApplyForTest.WaitAsync(TimeSpan.FromSeconds(5), ct);

        Assert.Equal(
            AdjustmentFormSpec.Fields(AdjustmentKind.Exposure).OfType<SliderField>().Count(),
            PropertiesPanelView.RowsForTest(workspace.Panels.PropertiesHost).Count
        );
        var created = document.Surface.Layers.Rows.Single(r => r.Adjustment == AdjustmentKind.Exposure);
        Assert.Equal(preset.Parameters, created.Parameters);
        Assert.False(AdjustmentsPanelView.PresetRowVisibleForTest(host));
        Assert.Empty(h.Errors);
    }

    [EditorFact]
    public async Task InAWorkspace_APresetThatFailsToApply_IsReportedUnderItsKindsName()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var surface = new FakeDocumentSurface();
        surface.EditPort.Throws = new InvalidOperationException("The disk is full.");
        h.Documents.Add(new EditorDocument(surface, "a.png", post: action => action()));
        var host = workspace.Panels.AdjustmentsHost;

        AdjustmentsPanelView.TileForTest(host, AdjustmentKind.Exposure).RightClickForTest();
        AdjustmentsPanelView.PresetTilesForTest(host)[1].ClickForTest();
        for (int i = 0; i < 500 && h.Errors.Count == 0; i++)
            await Task.Delay(10, ct);

        Assert.Equal("Couldn't finish Exposure: The disk is full.", Assert.Single(h.Errors));
    }

    [EditorFact]
    public async Task InAWorkspace_AnAdjustmentLayerBeingSelectedStillGivesAPicture()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var document = await h.OpenAsync(MinimalHostTests.Fixture());
        var host = workspace.Panels.AdjustmentsHost;
        var before = document.Surface.Layers.Rows.Length;
        await workspace.Commands.InvokeAsync(AdjustmentCoordinator.CommandFor(AdjustmentKind.Invert));
        for (int i = 0; i < 500 && document.Surface.Layers.Rows.Length == before; i++)
            await Task.Delay(10, ct);

        AdjustmentsPanelView.TileForTest(host, AdjustmentKind.Exposure).RightClickForTest();
        var tiles = AdjustmentsPanelView.PresetTilesForTest(host);
        for (int i = 0; i < 500 && !tiles.All(t => t.HasPictureForTest); i++)
            await Task.Delay(10, ct);

        Assert.All(tiles, t => Assert.True(t.HasPictureForTest));
    }
}
