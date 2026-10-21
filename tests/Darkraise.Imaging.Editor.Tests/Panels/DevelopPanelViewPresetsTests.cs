using System.Reflection;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Controls;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Testing;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

/// <summary>
/// The Presets group on screen (FR-DEV-04, decision D48; spec §6.5's thumbnail grid).
///
/// <para><b>Every test here DRIVES the tile it found</b>, through the tile's own enter, leave, click and
/// right-click paths, and asserts on what reached the port. A test that merely located the grid would pass
/// against tiles wired to nothing, which is exactly the defect this group can ship with.</para>
/// </summary>
[Collection("ThemeManager")]
public sealed class DevelopPanelViewPresetsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "df-preset-view-" + Path.GetRandomFileName());
    private readonly DevelopPresetStore _store;
    private readonly List<string> _reported = [];

    public DevelopPanelViewPresetsTests()
    {
        ThemeInitializer.Initialize();
        _store = new DevelopPresetStore(_root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    /// <summary>A preset that moves exposure and tone, so applying it is observable on the sliders.
    /// Captures Exposure EXPLICITLY alongside Tone: a Tone capture no longer carries exposure.</summary>
    private static DevelopPreset TonePreset(string name, double exposureEv) =>
        DevelopPreset.Capture(
            DevelopParameters.Defaults with
            {
                Tone = new() { ExposureEv = exposureEv },
            },
            DevelopPresetGroups.Tone | DevelopPresetGroups.Exposure,
            name,
            DevelopPresetSourceKind.Any
        );

    private (
        Panel Host,
        RecordingDevelopPort Port,
        DevelopPanelViewModel Model,
        DevelopPresetsViewModel Presets,
        IDisposable Attachment
    ) Attach(double vibrance = 0)
    {
        var host = new Panel();
        var port = new RecordingDevelopPort();
        var model = new DevelopPanelViewModel(port) { Vibrance = vibrance };
        var presets = new DevelopPresetsViewModel(_store, model, DevelopPresetSourceKind.Any, _reported.Add);
        var attachment = DevelopPanelView.Attach(host, model, presets, _ => false, (_, _) => { });
        // The Vibrance setter above already posted; the tests below assert on what the PRESET group
        // posts, so the opening noise is cleared here rather than counted around in every test.
        port.Posts.Clear();
        return (host, port, model, presets, attachment);
    }

    private static string[] Captions(Panel host) => [.. DevelopPanelView.PresetTilesForTest(host).Select(t => t.Caption)];

    private static PresetThumbnailTile Tile(Panel host, string name) =>
        DevelopPanelView.PresetTilesForTest(host).Single(t => t.Caption == name);

    private static int IndexOfChild(ContainerControl container, Func<Control, bool> match)
    {
        for (int i = 0; i < container.Children.Count; i++)
            if (match(container.Children[i]))
                return i;
        return -1;
    }

    [Fact]
    public void AnEmptyPresetGridSaysSoAndTheGridReturnsWithItsFirstTile()
    {
        var (host, _, _, presets, attachment) = Attach();
        using var attached = attachment;
        var grid = DevelopPanelView.PresetGridForTest(host);
        var empty = DevelopPanelView.PresetEmptyForTest(host);

        Assert.False(grid.Visible);
        Assert.True(empty.Visible);
        Assert.Equal(DevelopPanelView.PresetEmptyText, empty.Text);
        Assert.Equal(ThemeColor.Muted, empty.TextColor);

        presets.SaveCurrentAs("Mine", DevelopPresetGroups.Tone);

        Assert.True(grid.Visible);
        Assert.False(empty.Visible);
    }

    /// <summary>Decision D48 puts the group at the top: a preset is a choice about the whole look, so it
    /// comes before the parameters it moves. Asserted on the column's child ORDER, not on mere presence.</summary>
    [Fact]
    public void ThePresetGridSitsAboveTheWhiteBalanceSection()
    {
        var (host, _, _, _, attachment) = Attach();
        using var handle = attachment;

        var column = Assert.IsType<StackPanel>(Assert.Single(host.Children));
        int grid = IndexOfChild(column, c => c.Name == "PresetGrid");
        int whiteBalance = IndexOfChild(column, c => c is Collapsible { Title: "White Balance" });

        Assert.True(grid >= 0, "the develop column carries no preset grid at all");
        Assert.True(grid < whiteBalance, $"the preset grid is child {grid} and White Balance is child {whiteBalance}");
    }

    /// <summary>The store sorts by name; the grid must show that order and not the file system's.</summary>
    [Fact]
    public void TheGridCarriesEveryPresetInTheStoresOrder()
    {
        _store.Save(TonePreset("Vivid", 1));
        _store.Save(TonePreset("Mono", 2));
        _store.Save(TonePreset("Punch", 3));
        var (host, _, _, _, attachment) = Attach();
        using var handle = attachment;

        Assert.Equal(["Mono", "Punch", "Vivid"], Captions(host));
        Assert.All(DevelopPanelView.PresetTilesForTest(host), t => Assert.Equal(EditorMetrics.PresetTileLargeW, t.Width));
    }

    /// <summary>The posted record is asserted field by field against literals captured BEFORE the act.</summary>
    [Fact]
    public void HoveringATile_PostsThatPresetsPreview()
    {
        _store.Save(TonePreset("Punch", 2));
        var (host, port, _, _, attachment) = Attach(vibrance: 7);
        using var handle = attachment;

        Tile(host, "Punch").EnterForTest();

        var posted = Assert.Single(port.Posts);
        Assert.Equal(2, posted.Tone.ExposureEv);
        Assert.Equal(7, posted.Presence.Vibrance);
    }

    [Fact]
    public void LeavingATile_PostsTheSessionValueBack()
    {
        _store.Save(TonePreset("Punch", 2));
        var (host, port, _, _, attachment) = Attach(vibrance: 7);
        using var handle = attachment;
        var tile = Tile(host, "Punch");
        tile.EnterForTest();

        tile.LeaveForTest();

        Assert.Equal(2, port.Posts.Count);
        // 0, not the hovered preset's 2: the session never adopted the preview.
        Assert.Equal(0, port.Posts[^1].Tone.ExposureEv);
        Assert.Equal(7, port.Posts[^1].Presence.Vibrance);
    }

    [Fact]
    public void ClickingATile_AppliesItAndMovesTheExposureSlider()
    {
        _store.Save(TonePreset("Punch", 2));
        var (host, port, model, _, attachment) = Attach();
        using var handle = attachment;

        Tile(host, "Punch").ClickForTest();

        Assert.Equal(2, DevelopPanelView.SliderForTest(host, "Exposure").Value);
        Assert.Equal(2, model.Session.Tone.ExposureEv);
        Assert.Equal(2, Assert.Single(port.Posts).Tone.ExposureEv);
    }

    /// <summary>Each tile shows the preset applied to the session as it stands, through the port.</summary>
    [Fact]
    public async Task EachTileShowsItsPresetsThumbnail()
    {
        _store.Save(TonePreset("Mono", 1));
        _store.Save(TonePreset("Punch", 2));
        var port = new ThumbnailDevelopPort(DevelopParameters.Defaults with { Presence = new() { Vibrance = 7 } })
        {
            Thumbnail = p => new ThumbnailBitmap
            {
                Width = 1,
                Height = 1,
                Bgra = new byte[] { (byte)(p.Tone.ExposureEv * 10), 0, 0, 255 },
                HasContent = true,
            },
        };
        var host = new Panel();
        var model = new DevelopPanelViewModel(port);
        var presets = new DevelopPresetsViewModel(_store, model, DevelopPresetSourceKind.Any, _reported.Add);
        using var attachment = DevelopPanelView.Attach(host, model, presets, _ => false, (_, _) => { });

        await DevelopPanelView.PresetThumbnailsForTest(attachment);

        Assert.Equal(10, Tile(host, "Mono").Thumbnail!.Bgra.Span[0]);
        Assert.Equal(20, Tile(host, "Punch").Thumbnail!.Bgra.Span[0]);
        Assert.All(port.ThumbnailRequests, r => Assert.Equal(EditorMetrics.PresetThumbRender, r.MaxSize));
        Assert.All(port.ThumbnailRequests, r => Assert.Equal(7, r.Parameters.Presence.Vibrance));
    }

    /// <summary>One preset whose thumbnail render throws must not take the others down, and the load task
    /// must finish instead of faulting where nobody observes it.</summary>
    [Fact]
    public async Task AThumbnailThatThrows_LeavesItsTileBlankAndTheRestLoaded()
    {
        _store.Save(TonePreset("Mono", 1));
        _store.Save(TonePreset("Punch", 2));
        var port = new ThumbnailDevelopPort
        {
            Thumbnail = p =>
                p.Tone.ExposureEv == 1
                    ? throw new InvalidOperationException("render failed")
                    : new ThumbnailBitmap
                    {
                        Width = 1,
                        Height = 1,
                        Bgra = new byte[] { 20, 0, 0, 255 },
                        HasContent = true,
                    },
        };
        var host = new Panel();
        var model = new DevelopPanelViewModel(port);
        var presets = new DevelopPresetsViewModel(_store, model, DevelopPresetSourceKind.Any, _reported.Add);
        using var attachment = DevelopPanelView.Attach(host, model, presets, _ => false, (_, _) => { });

        await DevelopPanelView.PresetThumbnailsForTest(attachment);

        Assert.Null(Tile(host, "Mono").Thumbnail);
        Assert.Equal(20, Tile(host, "Punch").Thumbnail!.Bgra.Span[0]);
    }

    [Fact]
    public async Task AThumbnailThatThrows_ReachesTheHostsErrorReporter()
    {
        _store.Save(TonePreset("Mono", 1));
        var port = new ThumbnailDevelopPort { Thumbnail = _ => throw new InvalidOperationException("render failed") };
        var host = new Panel();
        var model = new DevelopPanelViewModel(port);
        var presets = new DevelopPresetsViewModel(_store, model, DevelopPresetSourceKind.Any, _reported.Add);
        using var attachment = DevelopPanelView.Attach(host, model, presets, _ => false, (_, _) => { });

        await DevelopPanelView.PresetThumbnailsForTest(attachment);

        var report = Assert.Single(_reported);
        Assert.Contains("Mono", report, StringComparison.Ordinal);
        Assert.Contains("render failed", report, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InACollapsedGroup_NothingRenders_UntilATileIsPainted()
    {
        _store.Save(TonePreset("Mono", 1));
        var port = new ThumbnailDevelopPort
        {
            Thumbnail = _ => new ThumbnailBitmap
            {
                Width = 1,
                Height = 1,
                Bgra = new byte[] { 10, 0, 0, 255 },
                HasContent = true,
            },
        };
        var group = new Collapsible { IsOpen = false };
        var host = new Panel();
        group.Content = host;
        var model = new DevelopPanelViewModel(port);
        var presets = new DevelopPresetsViewModel(_store, model, DevelopPresetSourceKind.Any, _reported.Add);
        using var attachment = DevelopPanelView.Attach(host, model, presets, _ => false, (_, _) => { });
        await DevelopPanelView.PresetThumbnailsForTest(attachment);

        Assert.Empty(port.ThumbnailRequests);

        group.IsOpen = true;
        Tile(host, "Mono")
            .PaintTile(
                new RecordingDrawingContext(),
                new Rectangle(0, 0, EditorMetrics.PresetTileLargeW, EditorMetrics.PresetTileImageH)
            );
        await DevelopPanelView.PresetThumbnailsForTest(attachment);

        Assert.Single(port.ThumbnailRequests);
        Assert.Equal(10, Tile(host, "Mono").Thumbnail!.Bgra.Span[0]);

        // The picture was set inside the paint, which queues one more paint; that repaint starts no second load.
        Tile(host, "Mono")
            .PaintTile(
                new RecordingDrawingContext(),
                new Rectangle(0, 0, EditorMetrics.PresetTileLargeW, EditorMetrics.PresetTileImageH)
            );
        await DevelopPanelView.PresetThumbnailsForTest(attachment);

        Assert.Single(port.ThumbnailRequests);
    }

    /// <summary>The renders are cancelled with the panel: the port's cancelled token ends the run, so the
    /// tiles after the one that disposed the panel are never asked for.</summary>
    [Fact]
    public async Task DisposingThePanelMidLoad_CancelsTheThumbnailsStillToCome()
    {
        _store.Save(TonePreset("Mono", 1));
        _store.Save(TonePreset("Punch", 2));
        IDisposable? disposeOnRequest = null;
        var port = new ThumbnailDevelopPort
        {
            Thumbnail = _ =>
            {
                disposeOnRequest?.Dispose();
                return null;
            },
        };
        var host = new Panel();
        var model = new DevelopPanelViewModel(port);
        var presets = new DevelopPresetsViewModel(_store, model, DevelopPresetSourceKind.Any, _reported.Add);
        var attachment = DevelopPanelView.Attach(host, model, presets, _ => false, (_, _) => { });
        await DevelopPanelView.PresetThumbnailsForTest(attachment);
        Assert.Equal(2, port.ThumbnailRequests.Count);
        disposeOnRequest = attachment;

        presets.SaveCurrentAs("Zed", DevelopPresetGroups.Tone);
        await DevelopPanelView.PresetThumbnailsForTest(attachment);

        Assert.Equal(3, port.ThumbnailRequests.Count);
    }

    /// <summary>The panel goes while a render is still out: the request's token is cancelled, and the picture that
    /// arrives afterwards is dropped rather than shown on a tile nobody can see.</summary>
    [Fact]
    public async Task DisposingWhileAThumbnailRenders_LeavesItsTileBlank_AndAsksForNoMore()
    {
        _store.Save(TonePreset("Mono", 1));
        _store.Save(TonePreset("Punch", 2));
        var render = new TaskCompletionSource<ThumbnailBitmap?>();
        CancellationToken asked = default;
        var port = new ThumbnailDevelopPort
        {
            PendingThumbnail = (_, ct) =>
            {
                asked = ct;
                return render.Task;
            },
        };
        var host = new Panel();
        var model = new DevelopPanelViewModel(port);
        var presets = new DevelopPresetsViewModel(_store, model, DevelopPresetSourceKind.Any, _reported.Add);
        var attachment = DevelopPanelView.Attach(host, model, presets, _ => false, (_, _) => { });
        var loading = DevelopPanelView.PresetThumbnailsForTest(attachment);
        var tile = DevelopPanelView.PresetTilesForTest(host)[0];
        Assert.Single(port.ThumbnailRequests);

        attachment.Dispose();
        render.SetResult(
            new ThumbnailBitmap
            {
                Width = 1,
                Height = 1,
                Bgra = new byte[] { 1, 2, 3, 255 },
                HasContent = true,
            }
        );
        await loading;

        Assert.True(asked.IsCancellationRequested);
        Assert.False(tile.HasPictureForTest);
        Assert.Single(port.ThumbnailRequests);
    }

    /// <summary>A rebuilt grid asks for exactly its own tiles' pictures: tiles of the previous build must
    /// not shift which preset a request is for.</summary>
    [Fact]
    public async Task AfterTheGridIsRebuilt_EachTileStillShowsItsOwnPresetsThumbnail()
    {
        _store.Save(TonePreset("Mono", 1));
        _store.Save(TonePreset("Punch", 2));
        var port = new ThumbnailDevelopPort
        {
            Thumbnail = p => new ThumbnailBitmap
            {
                Width = 1,
                Height = 1,
                Bgra = new byte[] { (byte)(p.Tone.ExposureEv * 10), 0, 0, 255 },
                HasContent = true,
            },
        };
        var host = new Panel();
        var model = new DevelopPanelViewModel(port);
        var presets = new DevelopPresetsViewModel(_store, model, DevelopPresetSourceKind.Any, _reported.Add);
        using var attachment = DevelopPanelView.Attach(host, model, presets, _ => false, (_, _) => { });

        presets.SaveCurrentAs("Zed", DevelopPresetGroups.Tone);
        await DevelopPanelView.PresetThumbnailsForTest(attachment);

        Assert.Equal(10, Tile(host, "Mono").Thumbnail!.Bgra.Span[0]);
        Assert.Equal(20, Tile(host, "Punch").Thumbnail!.Bgra.Span[0]);
        Assert.Equal(0, Tile(host, "Zed").Thumbnail!.Bgra.Span[0]);
    }

    /// <summary>Applying a preset sets the notice from inside the tile's own click, so a notice change must
    /// leave the tiles and their pictures alone.</summary>
    [Fact]
    public async Task ANoticeOnlyChange_KeepsTheTilesAndRendersNothingAgain()
    {
        _store.Save(TonePreset("Punch", 2));
        var port = new ThumbnailDevelopPort();
        var host = new Panel();
        var model = new DevelopPanelViewModel(port);
        var presets = new DevelopPresetsViewModel(_store, model, DevelopPresetSourceKind.Any, _reported.Add);
        using var attachment = DevelopPanelView.Attach(host, model, presets, _ => false, (_, _) => { });
        await DevelopPanelView.PresetThumbnailsForTest(attachment);
        var before = Tile(host, "Punch");
        int requests = port.ThumbnailRequests.Count;
        Assert.Equal(1, requests);

        presets.SaveCurrentAs("Punch", DevelopPresetGroups.Tone);

        Assert.True(DevelopPanelView.PresetNoticeForTest(host).Visible);
        Assert.Same(before, Tile(host, "Punch"));
        Assert.Equal(requests, port.ThumbnailRequests.Count);
    }

    [Fact]
    public void TheNoticeLineShowsWhatTheBrowserHasToSay()
    {
        _store.Save(TonePreset("Punch", 2));
        File.WriteAllText(Path.Combine(_root, "Broken" + DevelopPresetStore.Extension), "{ not");
        var (host, _, _, _, attachment) = Attach();
        using var handle = attachment;

        var notice = DevelopPanelView.PresetNoticeForTest(host);

        Assert.True(notice.Visible, "the browser had something to say and the line was hidden");
        Assert.Equal("1 preset file(s) could not be read.", notice.Text);
    }

    [Fact]
    public void TheNoticeLineIsHiddenWhenThereIsNothingToSay()
    {
        _store.Save(TonePreset("Punch", 2));
        var (host, _, _, _, attachment) = Attach();
        using var handle = attachment;

        var notice = DevelopPanelView.PresetNoticeForTest(host);

        Assert.False(notice.Visible);
        Assert.Equal("", notice.Text);
    }

    [Fact]
    public void ARefusedSave_ReachesTheNoticeLineAfterTheGroupIsBuilt()
    {
        _store.Save(TonePreset("Punch", 2));
        var (host, _, _, presets, attachment) = Attach();
        using var handle = attachment;
        Assert.False(DevelopPanelView.PresetNoticeForTest(host).Visible);

        presets.SaveCurrentAs("Punch", DevelopPresetGroups.Tone);

        var notice = DevelopPanelView.PresetNoticeForTest(host);
        Assert.True(notice.Visible);
        Assert.Equal("A preset named \"Punch\" already exists.", notice.Text);
    }

    [Fact]
    public void SavingAPreset_AddsItsTileToTheGridOnScreen()
    {
        var (host, _, _, presets, attachment) = Attach();
        using var handle = attachment;
        Assert.Empty(Captions(host));

        presets.SaveCurrentAs("Punch", DevelopPresetGroups.Tone);

        Assert.Equal(["Punch"], Captions(host));
    }

    /// <summary>Disposing must leave nothing live: a hover arriving after the panel is gone would post into
    /// a session the person has already left. The identical hover is raised BEFORE disposal first.</summary>
    [Fact]
    public void AfterDisposal_AHoverPostsNothing()
    {
        _store.Save(TonePreset("Punch", 2));
        var (host, port, _, _, attachment) = Attach();
        var tile = Tile(host, "Punch");
        tile.EnterForTest();
        Assert.Single(port.Posts);
        tile.LeaveForTest();
        attachment.Dispose();
        port.Posts.Clear();

        tile.EnterForTest();

        Assert.Empty(port.Posts);
    }

    /// <summary>The menu is the only way to reach Rename and Delete, so every tile carries both.</summary>
    [Fact]
    public void EveryTilesMenuOffersRenameAndDelete()
    {
        _store.Save(TonePreset("Punch", 2));
        var (host, _, _, _, attachment) = Attach();
        using var handle = attachment;

        var menu = Tile(host, "Punch").ContextMenu;

        Assert.NotNull(menu);
        Assert.Equal(["Rename…", "Delete"], menu.Items.Where(i => !i.IsSeparator).Select(i => i.Text).ToArray());
    }

    /// <summary>Delete needs no prompt, so the menu row can be proved end to end, through the menu the view
    /// built.</summary>
    [Fact]
    public void TheMenusDeleteRow_RemovesThePresetAndItsTile()
    {
        _store.Save(TonePreset("Punch", 2));
        _store.Save(TonePreset("Vivid", 1));
        var (host, _, _, _, attachment) = Attach();
        using var handle = attachment;

        Tile(host, "Punch").ContextMenu!.Items.Single(i => i.Text == "Delete").Command!.Execute(null);

        Assert.Equal(["Vivid"], Captions(host));
        Assert.False(_store.Exists("Punch"));
    }

    /// <summary>The driver darkfoto's tests reach the grid through: names, hover, leave and apply, each by
    /// the preset's name.</summary>
    [Fact]
    public void TheDriverReachesTheGridByName()
    {
        _store.Save(TonePreset("Punch", 2));
        var (host, port, model, _, attachment) = Attach();
        using var handle = attachment;

        Assert.Equal(["Punch"], DevelopPanelViewDriver.PresetNamesForTest(host));
        DevelopPanelViewDriver.HoverPresetForTest(host, "Punch");
        DevelopPanelViewDriver.LeavePresetForTest(host, "Punch");
        DevelopPanelViewDriver.ApplyPresetForTest(host, "Punch");

        Assert.Equal([2.0, 0.0, 2.0], port.Posts.Select(p => p.Tone.ExposureEv));
        Assert.Equal(2, model.Session.Tone.ExposureEv);
    }

    /// <summary>darkfoto's tests still reach the presets through <c>PresetListForTest</c>: they read its
    /// rows and raise its field-like events by reflection, exactly as here. The compatibility list must
    /// carry the grid's names and drive the tiles with the old list's meaning: a row hovers, -1 leaves, an
    /// activation applies.</summary>
    [Fact]
    public void TheDriversPresetListStillDrivesTheGrid()
    {
        _store.Save(TonePreset("Mono", 1));
        _store.Save(TonePreset("Punch", 2));
        var (host, port, model, _, attachment) = Attach();
        using var handle = attachment;

        var list = DevelopPanelViewDriver.PresetListForTest(host);
        Assert.Equal(["Mono", "Punch"], list.Items);
        RaiseIndexEvent(list, nameof(ListBox.HoveredIndexChanged), list.Items.IndexOf("Punch"));
        RaiseIndexEvent(list, nameof(ListBox.HoveredIndexChanged), -1);
        RaiseIndexEvent(DevelopPanelViewDriver.PresetListForTest(host), nameof(ListBox.ItemActivated), 1);

        Assert.Equal([2.0, 0.0, 2.0], port.Posts.Select(p => p.Tone.ExposureEv));
        Assert.Equal(2, model.Session.Tone.ExposureEv);
    }

    private static void RaiseIndexEvent(ListBox list, string name, int index)
    {
        var field = typeof(ListBox).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance);
        ((Action<int>?)field!.GetValue(list))?.Invoke(index);
    }

    // The UI half of the exposure split: the tick-box exists and starts CLEARED.
    [Fact]
    public void SaveCurrentAs_OffersExposureAsItsOwnTickBox_ClearedByDefault()
    {
        var options = DevelopPanelView.CaptureOptionsForTest(showsCameraProfiles: true);

        var exposure = Assert.Single(options, o => o.Group == DevelopPresetGroups.Exposure);
        Assert.Equal("Exposure", exposure.Label);
        Assert.False(exposure.Checked);
        Assert.True(Assert.Single(options, o => o.Group == DevelopPresetGroups.Tone).Checked);
        Assert.False(Assert.Single(options, o => o.Group == DevelopPresetGroups.CameraProfile).Checked);
    }
}
