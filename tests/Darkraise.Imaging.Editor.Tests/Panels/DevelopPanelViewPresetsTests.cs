using System.Reflection;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

/// <summary>
/// The Presets group on screen (FR-DEV-04, decision D48).
///
/// <para><b>Every test here DRIVES the control it found.</b> A test that merely located the list would
/// pass against a list wired to nothing, which is exactly the defect this group can ship with — so the
/// hover and activation events are raised on the real <see cref="ListBox"/> instance the view built and
/// the assertion is on what reached the port. Those events are field-like and can only be raised from
/// inside <c>Darkraise.Win32UI</c>, so they are raised through the same reflection trick
/// <c>NewDocumentDialogTests.RaiseClick</c> and <c>ColorPanelViewTests.RaiseClick</c> already use;
/// re-entering the view's own handler through a seam would prove the handler and not the subscription.
/// </para>
/// </summary>
public sealed class DevelopPanelViewPresetsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "df-preset-view-" + Path.GetRandomFileName());
    private readonly DevelopPresetStore _store;
    private readonly List<string> _reported = [];

    public DevelopPanelViewPresetsTests() => _store = new DevelopPresetStore(_root);

    [Fact]
    public void AnEmptyPresetListSaysSoAndTheListReturnsWithItsFirstRow()
    {
        var (host, _, _, presets, attachment) = Attach();
        using var attached = attachment;
        var list = DevelopPanelView.PresetListForTest(host);
        var empty = DevelopPanelView.PresetEmptyForTest(host);

        Assert.False(list.Visible);
        Assert.True(empty.Visible);
        Assert.Equal(DevelopPanelView.PresetEmptyText, empty.Text);
        Assert.Equal(ThemeColor.Muted, empty.TextColor);

        presets.SaveCurrentAs("Mine", DevelopPresetGroups.Tone);

        Assert.True(list.Visible);
        Assert.False(empty.Visible);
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

    private static string[] Rows(Panel host) => [.. DevelopPanelView.PresetListForTest(host).Items];

    private static int RowOf(Panel host, string name) => DevelopPanelView.PresetListForTest(host).Items.IndexOf(name);

    /// <summary>Raises the list's own <see cref="ListBox.HoveredIndexChanged"/> — the real subscription
    /// the view made, not a re-entry into its handler.</summary>
    private static void RaiseHovered(ListBox list, int index) =>
        RaiseIndexEvent(list, nameof(ListBox.HoveredIndexChanged), index);

    private static void RaiseActivated(ListBox list, int index) => RaiseIndexEvent(list, nameof(ListBox.ItemActivated), index);

    private static void RaiseIndexEvent(ListBox list, string name, int index)
    {
        var field = typeof(ListBox).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance);
        ((Action<int>?)field!.GetValue(list))?.Invoke(index);
    }

    private static int IndexOfChild(ContainerControl container, Func<Control, bool> match)
    {
        for (int i = 0; i < container.Children.Count; i++)
            if (match(container.Children[i]))
                return i;
        return -1;
    }

    /// <summary>Decision D48 puts the group at the top: a preset is a choice about the whole look, so it
    /// comes before the parameters it moves. Asserted on the column's child ORDER, not on mere presence,
    /// which a group appended below the sliders would satisfy just as well.</summary>
    [Fact]
    public void ThePresetListSitsAboveTheWhiteBalanceCaption()
    {
        var (host, _, _, _, attachment) = Attach();
        using var handle = attachment;

        var column = Assert.IsType<StackPanel>(Assert.Single(host.Children));
        int list = IndexOfChild(column, c => c is ListBox);
        int whiteBalance = IndexOfChild(column, c => c is Collapsible { Title: "White Balance" });

        Assert.True(list >= 0, "the develop column carries no preset list at all");
        Assert.True(
            list < whiteBalance,
            $"the preset list is child {list} and the White Balance caption is child {whiteBalance}, "
                + "but decision D48 puts the presets group above every section"
        );
    }

    /// <summary>The store sorts by name; the list must show that order and not the file system's.</summary>
    [Fact]
    public void TheListCarriesEveryPresetInTheStoresOrder()
    {
        _store.Save(TonePreset("Vivid", 1));
        _store.Save(TonePreset("Mono", 2));
        _store.Save(TonePreset("Punch", 3));
        var (host, _, _, _, attachment) = Attach();
        using var handle = attachment;

        Assert.Equal(["Mono", "Punch", "Vivid"], Rows(host));
    }

    /// <summary>The posted record is asserted field by field against literals captured BEFORE the act:
    /// comparing it against the session read afterwards would also pass if hovering had wrongly adopted
    /// the preset, and comparing it against a second <c>AppliedTo</c> call would only prove the view
    /// calls the method the assertion calls.</summary>
    [Fact]
    public void HoveringARow_PostsThatPresetsPreview()
    {
        _store.Save(TonePreset("Punch", 2));
        var (host, port, _, _, attachment) = Attach(vibrance: 7);
        using var handle = attachment;

        RaiseHovered(DevelopPanelView.PresetListForTest(host), RowOf(host, "Punch"));

        var posted = Assert.Single(port.Posts);
        Assert.Equal(2, posted.Tone.ExposureEv);
        Assert.Equal(7, posted.Presence.Vibrance);
    }

    /// <summary>The framework collapses the pointer leaving the control, moving past the last row and
    /// moving onto the scrollbar onto one <c>-1</c>. That single value is the whole leave path, so it
    /// must put the session's own picture back.</summary>
    [Fact]
    public void LeavingTheRows_PostsTheSessionValueBack()
    {
        _store.Save(TonePreset("Punch", 2));
        var (host, port, _, _, attachment) = Attach(vibrance: 7);
        using var handle = attachment;
        var list = DevelopPanelView.PresetListForTest(host);
        RaiseHovered(list, RowOf(host, "Punch"));

        RaiseHovered(list, -1);

        Assert.Equal(2, port.Posts.Count);
        // 0, not the hovered preset's 2: the session never adopted the preview, so leaving must put the
        // exposure the person actually has back on the canvas.
        Assert.Equal(0, port.Posts[^1].Tone.ExposureEv);
        Assert.Equal(7, port.Posts[^1].Presence.Vibrance);
    }

    [Fact]
    public void ActivatingARow_AppliesItAndMovesTheExposureSlider()
    {
        _store.Save(TonePreset("Punch", 2));
        var (host, port, model, _, attachment) = Attach();
        using var handle = attachment;

        RaiseActivated(DevelopPanelView.PresetListForTest(host), RowOf(host, "Punch"));

        Assert.Equal(2, DevelopPanelView.SliderForTest(host, "Exposure").Value);
        Assert.Equal(2, model.Session.Tone.ExposureEv);
        Assert.Equal(2, Assert.Single(port.Posts).Tone.ExposureEv);
    }

    /// <summary>A preset file this build cannot read is skipped by the scan, and the skipped count is the
    /// notice. A preset silently missing from the list is indistinguishable from one the person never
    /// saved, which is why the line exists at all.</summary>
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

    /// <summary>The line is not painted once at construction: a refusal has to reach the label that is
    /// already on screen.</summary>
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

    /// <summary>The list follows the store, not only the store as it stood when the panel opened.</summary>
    [Fact]
    public void SavingAPreset_AddsItsRowToTheListOnScreen()
    {
        var (host, _, _, presets, attachment) = Attach();
        using var handle = attachment;
        Assert.Empty(Rows(host));

        presets.SaveCurrentAs("Punch", DevelopPresetGroups.Tone);

        Assert.Equal(["Punch"], Rows(host));
    }

    /// <summary>Disposing must leave nothing subscribed: a hover arriving after the panel is gone would
    /// post into a session the person has already left. The identical hover is raised BEFORE disposal
    /// first — otherwise a list wired to nothing at all would satisfy the empty-posts assertion.</summary>
    [Fact]
    public void AfterDisposal_AHoverPostsNothing()
    {
        _store.Save(TonePreset("Punch", 2));
        var (host, port, _, _, attachment) = Attach();
        var list = DevelopPanelView.PresetListForTest(host);
        int row = RowOf(host, "Punch");
        RaiseHovered(list, row);
        Assert.Single(port.Posts);
        // -1 first, so the hover the disposal has to silence is a fresh enter rather than one the
        // view-model would ignore as a repeat of the row it is already previewing.
        RaiseHovered(list, -1);
        attachment.Dispose();
        port.Posts.Clear();

        RaiseHovered(list, row);

        Assert.Empty(port.Posts);
    }

    /// <summary>The menu is the only way to reach Rename and Delete, so it has to carry both rows for a
    /// real row and nothing at all for the empty space below the last one.</summary>
    [Fact]
    public void TheRowMenuOffersRenameAndDelete()
    {
        _store.Save(TonePreset("Punch", 2));
        var (host, _, _, _, attachment) = Attach();
        using var handle = attachment;
        var list = DevelopPanelView.PresetListForTest(host);

        var menu = list.ItemContextMenu!(RowOf(host, "Punch"));

        Assert.NotNull(menu);
        Assert.Equal(["Rename…", "Delete"], menu.Items.Where(i => !i.IsSeparator).Select(i => i.Text).ToArray());
        Assert.Null(list.ItemContextMenu!(list.Items.Count));
    }

    /// <summary>Delete needs no prompt, so the menu row can be proved end to end — through the menu the
    /// view built, not through the view-model behind it.</summary>
    [Fact]
    public void TheMenusDeleteRow_RemovesThePresetAndItsRow()
    {
        _store.Save(TonePreset("Punch", 2));
        _store.Save(TonePreset("Vivid", 1));
        var (host, _, _, _, attachment) = Attach();
        using var handle = attachment;
        var list = DevelopPanelView.PresetListForTest(host);
        var menu = list.ItemContextMenu!(RowOf(host, "Punch"))!;

        menu.Items.Single(i => i.Text == "Delete").Command!.Execute(null);

        Assert.Equal(["Vivid"], Rows(host));
        Assert.False(_store.Exists("Punch"));
    }

    // The UI half of the exposure split. Without this nothing pins that the tick-box exists at all, and
    // nothing pins that it starts CLEARED — which is the part that keeps a saved look from carrying one
    // photograph's exposure onto every other one.
    [Fact]
    public void SaveCurrentAs_OffersExposureAsItsOwnTickBox_ClearedByDefault()
    {
        var options = DevelopPanelView.CaptureOptionsForTest(showsCameraProfiles: true);

        var exposure = Assert.Single(options, o => o.Group == DevelopPresetGroups.Exposure);
        Assert.Equal("Exposure", exposure.Label);
        Assert.False(exposure.Checked);

        // Tone still starts ticked, so this is not "everything defaults to off" passing by accident.
        Assert.True(Assert.Single(options, o => o.Group == DevelopPresetGroups.Tone).Checked);
        Assert.False(Assert.Single(options, o => o.Group == DevelopPresetGroups.CameraProfile).Checked);
    }
}
