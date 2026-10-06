using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Formats.Dcp;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

public sealed class DevelopPresetsViewModelTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "df-preset-vm-" + Path.GetRandomFileName()
    );
    private readonly DevelopPresetStore _store;
    private readonly List<string> _reported = [];

    public DevelopPresetsViewModelTests() => _store = new DevelopPresetStore(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private static DevelopParameters Look(double vibrance) =>
        DevelopParameters.Defaults with
        {
            Presence = new() { Vibrance = vibrance },
        };

    /// <summary>A preset that moves exposure and tone, so applying it is observable. Captures Exposure
    /// EXPLICITLY alongside Tone: since exposure became its own group a Tone capture no longer carries
    /// it, and these tests use the exposure reading as their proof that the browser posted at all.</summary>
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

    private static (RecordingDevelopPort Port, DevelopPanelViewModel Owner) Owner(double vibrance)
    {
        var port = new RecordingDevelopPort();
        var owner = new DevelopPanelViewModel(port) { Vibrance = vibrance };
        return (port, owner);
    }

    private DevelopPresetsViewModel Browser(
        DevelopPanelViewModel owner,
        DevelopPresetSourceKind kind = DevelopPresetSourceKind.Any
    ) => new(_store, owner, kind, _reported.Add);

    private static int IndexOf(DevelopPresetsViewModel vm, string name)
    {
        for (int i = 0; i < vm.Presets.Count; i++)
            if (vm.Presets[i].Name == name)
                return i;
        throw new InvalidOperationException($"no preset named {name} in the list");
    }

    // The posted value is asserted field by field against literals captured before the act: comparing
    // it against a second call to AppliedTo would only prove the view-model calls the same method the
    // assertion does, and comparing it against owner.Session read afterwards would also pass if
    // hovering had wrongly adopted the preset.
    [Fact]
    public void HoverEnter_PreviewsTheAppliedParameters()
    {
        var (port, owner) = Owner(7);
        _store.Save(TonePreset("Punch", 2));
        var vm = Browser(owner);
        port.Posts.Clear();

        vm.HoverEnter(IndexOf(vm, "Punch"));

        var posted = Assert.Single(port.Posts);
        Assert.Equal(2, posted.Tone.ExposureEv);
        Assert.Equal(7, posted.Presence.Vibrance);
        Assert.Equal(0, owner.Session.Tone.ExposureEv);
        Assert.Equal(7, owner.Session.Presence.Vibrance);
    }

    // port.Current is deliberately left at a THIRD value: a restore built from it would post -55, a
    // restore built from the session posts 7, and the two can never be confused.
    [Fact]
    public void HoverLeave_PostsTheOwnersSessionValue()
    {
        var (port, owner) = Owner(7);
        _store.Save(TonePreset("Punch", 2));
        var vm = Browser(owner);
        vm.HoverEnter(IndexOf(vm, "Punch"));
        port.TrackCurrent = false;
        port.Current = Look(-55);
        port.Posts.Clear();

        vm.HoverLeave();

        var posted = Assert.Single(port.Posts);
        Assert.Equal(7, posted.Presence.Vibrance);
        Assert.Equal(0, posted.Tone.ExposureEv);
    }

    // Spec section 1.4 fact 2 at the browser level: the adapter has not caught up to the drag, so a
    // preview built over port.Current would silently throw the drag away.
    [Fact]
    public void HoverEnter_AfterASliderDrag_PreviewsOnTopOfTheDraggedValue()
    {
        var port = new RecordingDevelopPort { TrackCurrent = false };
        var owner = new DevelopPanelViewModel(port) { Vibrance = 42 };
        _store.Save(TonePreset("Punch", 2));
        var vm = Browser(owner);
        port.Posts.Clear();

        vm.HoverEnter(IndexOf(vm, "Punch"));

        var posted = Assert.Single(port.Posts);
        Assert.Equal(42, posted.Presence.Vibrance);
        Assert.Equal(2, posted.Tone.ExposureEv);
    }

    // FR-DEV-04's "one click" clause, and the assertion is a COUNT on purpose: an implementation that
    // adopted one group at a time would post three revisions the person would see as three steps, and
    // every last-value-wins assertion would still pass.
    [Fact]
    public void Apply_PostsExactlyOneUpdate()
    {
        var (port, owner) = Owner(7);
        _store.Save(
            DevelopPreset.Capture(
                DevelopParameters.Defaults with
                {
                    Tone = new() { ExposureEv = 2 },
                    Presence = new() { Vibrance = 33 },
                    WhiteBalance = new() { Mode = WhiteBalanceMode.Custom, TemperatureK = 8000 },
                },
                DevelopPresetGroups.Tone
                    | DevelopPresetGroups.Exposure
                    | DevelopPresetGroups.Presence
                    | DevelopPresetGroups.WhiteBalance,
                "Everything",
                DevelopPresetSourceKind.Any
            )
        );
        var vm = Browser(owner);
        port.Posts.Clear();

        vm.Apply(IndexOf(vm, "Everything"));

        Assert.Single(port.Posts);
    }

    [Fact]
    public void Apply_MovesTheOwnersSliders()
    {
        var (_, owner) = Owner(7);
        _store.Save(
            DevelopPreset.Capture(
                Look(33),
                DevelopPresetGroups.Presence,
                "Pop",
                DevelopPresetSourceKind.Any
            )
        );
        var vm = Browser(owner);

        vm.Apply(IndexOf(vm, "Pop"));

        Assert.Equal(33, owner.Vibrance);
        Assert.Equal(33, owner.Session.Presence.Vibrance);
    }

    // The preset was captured on a rendered file and this document is raw, so its temperature is not
    // portable (spec section 3.8). The other groups still land, and the person is told which did not.
    [Fact]
    public void Apply_AcrossASourceKindMismatch_ReportsTheSkippedGroup()
    {
        var (_, owner) = Owner(7);
        _store.Save(
            DevelopPreset.Capture(
                DevelopParameters.Defaults with
                {
                    Tone = new() { ExposureEv = 2 },
                    WhiteBalance = new() { Mode = WhiteBalanceMode.Custom, TemperatureK = 8000 },
                },
                DevelopPresetGroups.Tone
                    | DevelopPresetGroups.Exposure
                    | DevelopPresetGroups.WhiteBalance,
                "Rendered look",
                DevelopPresetSourceKind.Rendered
            )
        );
        var vm = Browser(owner, DevelopPresetSourceKind.Raw);

        vm.Apply(IndexOf(vm, "Rendered look"));

        Assert.NotNull(vm.Notice);
        Assert.Contains("white balance", vm.Notice, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(2, owner.Session.Tone.ExposureEv);
        Assert.Equal(WhiteBalanceMode.AsShot, owner.Session.WhiteBalance.Mode);
        Assert.Equal(6500, owner.Session.WhiteBalance.TemperatureK);
    }

    // Empty alone would also be produced by a view-model that never posts at all, so the same test
    // proves Apply still reaches the canvas with the gate up.
    [Fact]
    public void SuppressPreview_StopsHoverFromPosting()
    {
        var (port, owner) = Owner(7);
        _store.Save(TonePreset("Punch", 2));
        var vm = Browser(owner);
        vm.SuppressPreview = true;
        port.Posts.Clear();

        vm.HoverEnter(IndexOf(vm, "Punch"));
        Assert.Empty(port.Posts);

        vm.HoverLeave();
        Assert.Empty(port.Posts);

        vm.Apply(IndexOf(vm, "Punch"));
        Assert.Equal(2, Assert.Single(port.Posts).Tone.ExposureEv);
    }

    [Fact]
    public void SaveCurrentAs_WritesThroughTheStoreAndRefreshes()
    {
        var (_, owner) = Owner(7);
        owner.ExposureEv = 3;
        var vm = Browser(owner);

        vm.SaveCurrentAs(
            "Mine",
            DevelopPresetGroups.Tone | DevelopPresetGroups.Exposure | DevelopPresetGroups.Presence
        );

        var saved = Assert.Single(vm.Presets);
        Assert.Equal("Mine", saved.Name);
        // The captured VALUES, not merely the row: a save that wrote Defaults would still list here.
        Assert.Equal(3, saved.ExposureEv);
        Assert.Equal(7, saved.Presence?.Vibrance);
        Assert.Null(saved.WhiteBalance);
        Assert.Null(vm.Notice);
        Assert.True(_store.Exists("Mine"));
    }

    [Fact]
    public void SaveCurrentAs_WithADuplicateName_ReportsAndDoesNotThrow()
    {
        var (_, owner) = Owner(7);
        _store.Save(TonePreset("Punch", 2));
        var vm = Browser(owner);

        vm.SaveCurrentAs("Punch", DevelopPresetGroups.Tone);

        Assert.NotNull(vm.Notice);
        Assert.Contains("Punch", vm.Notice, StringComparison.Ordinal);
        Assert.Contains("already exists", vm.Notice, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(vm.Notice, _reported);
        // The refused save must not have overwritten the preset that was already there.
        Assert.Equal(2, Assert.Single(vm.Presets).ExposureEv);
    }

    [Fact]
    public void Rename_And_Delete_UpdateTheList()
    {
        var (_, owner) = Owner(7);
        _store.Save(TonePreset("Punch", 2));
        _store.Save(TonePreset("Soft", -1));
        var vm = Browser(owner);

        vm.Rename(IndexOf(vm, "Punch"), "Punchier");

        Assert.Equal(2, vm.Presets.Count);
        Assert.Contains(vm.Presets, p => p.Name == "Punchier");
        Assert.DoesNotContain(vm.Presets, p => p.Name == "Punch");

        vm.Delete(IndexOf(vm, "Soft"));

        Assert.Equal("Punchier", Assert.Single(vm.Presets).Name);
        Assert.False(_store.Exists("Soft"));
    }

    // ---- stale row indices --------------------------------------------------------------------
    //
    // Every one of the four index-taking methods is handed a row number straight from a list control,
    // which can name a row a Refresh has already removed -- a preset deleted in Explorer, or the
    // rename that just reordered the list. Out of range must be nothing done, NOT an exception into a
    // UI event handler, which is what Guarded's own contract says: ArgumentOutOfRangeException is not
    // in its catch list, so an unguarded Rename or Delete would escape it entirely.
    //
    // Each case drives a real hover cycle FIRST and asserts the two posts it makes, so the "nothing
    // was posted" assertion below is protecting a port that demonstrably records rather than one that
    // was never going to have anything in it.

    /// <summary>A browser over exactly one preset named Punch, with the port already proven to record
    /// posts. Index 0 is the only valid row, so -1 and 1 are both stale.</summary>
    private (
        RecordingDevelopPort Port,
        DevelopPanelViewModel Owner,
        DevelopPresetsViewModel Vm
    ) OneRowBrowser()
    {
        var (port, owner) = Owner(7);
        _store.Save(TonePreset("Punch", 2));
        var vm = Browser(owner);
        Assert.Single(vm.Presets);
        port.Posts.Clear(); // the Vibrance setter above posted once

        vm.HoverEnter(0);
        vm.HoverLeave();
        Assert.Equal(2, port.Posts.Count);
        port.Posts.Clear();

        return (port, owner, vm);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void HoverEnter_WithAStaleRowIndex_PreviewsNothing(int stale)
    {
        var (port, owner, vm) = OneRowBrowser();

        vm.HoverEnter(stale);

        Assert.Empty(port.Posts);
        Assert.Null(vm.Notice);
        // A stale enter that had marked itself previewing before checking the index would leave a
        // phantom restore behind for the next leave to post.
        vm.HoverLeave();
        Assert.Empty(port.Posts);
        Assert.Equal(7, owner.Session.Presence.Vibrance);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void Apply_WithAStaleRowIndex_AdoptsNothing(int stale)
    {
        var (port, owner, vm) = OneRowBrowser();
        var session = owner.Session;

        vm.Apply(stale);

        Assert.Empty(port.Posts);
        Assert.Null(vm.Notice);
        Assert.Equal(session, owner.Session);
        Assert.Equal(7, owner.Session.Presence.Vibrance);
        Assert.False(owner.CanRestoreApplied);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void Rename_WithAStaleRowIndex_TouchesNoFile(int stale)
    {
        var (port, _, vm) = OneRowBrowser();

        vm.Rename(stale, "Renamed");

        Assert.True(_store.Exists("Punch"));
        Assert.False(_store.Exists("Renamed"));
        Assert.Equal("Punch", Assert.Single(vm.Presets).Name);
        Assert.Empty(port.Posts);
        // A no-op must not masquerade as a reported failure: the person clicked a row that is gone,
        // which is not an error to put in front of them.
        Assert.Null(vm.Notice);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void Delete_WithAStaleRowIndex_TouchesNoFile(int stale)
    {
        var (port, _, vm) = OneRowBrowser();

        vm.Delete(stale);

        Assert.True(_store.Exists("Punch"));
        Assert.Equal("Punch", Assert.Single(vm.Presets).Name);
        // Read the folder back rather than only the cached list, since a Delete that removed the file
        // without refreshing would leave the row standing and pass on the list alone.
        vm.Refresh();
        Assert.Equal(2, Assert.Single(vm.Presets).ExposureEv);
        Assert.Empty(port.Posts);
        Assert.Null(vm.Notice);
    }

    // A preset silently missing from the list is indistinguishable from one that was never saved, so
    // the count is shown rather than logged.
    [Fact]
    public void Refresh_WithSkippedFiles_SaysHowManyWereSkipped()
    {
        var (_, owner) = Owner(7);
        _store.Save(TonePreset("Punch", 2));
        var vm = Browser(owner);
        Assert.Null(vm.Notice);
        File.WriteAllText(
            Path.Combine(_root, "Broken" + DevelopPresetStore.Extension),
            "{ this is not json"
        );

        vm.Refresh();

        Assert.NotNull(vm.Notice);
        Assert.Contains("1", vm.Notice, StringComparison.Ordinal);
        Assert.Equal("Punch", Assert.Single(vm.Presets).Name);
    }

    // Task brief step 5, pinned here rather than re-derived. A preset can carry a camera-profile id
    // that is not installed on this machine, and the picker's missing-profile placeholder was computed
    // once at document open for the document's OWN id, so it cannot cover this one. The record takes
    // the id; the picker reads null and shows "Embedded matrix", which is exactly what the canvas is
    // rendering -- see DevelopCompositeProviderTests.AnUnresolvableProfileIdentity_RendersAsTheEmbeddedMatrix.
    [Fact]
    public void Apply_WithAProfileIdThisMachineCannotResolve_TakesTheIdAndReadsBackAsEmbedded()
    {
        var port = new RecordingDevelopPort
        {
            CameraProfiles =
            [
                new CameraProfileInfo(
                    "installed-hash",
                    "Adobe Standard",
                    "ILCE-6400",
                    "C:/a.dcp",
                    40
                ),
            ],
        };
        var owner = new DevelopPanelViewModel(port);
        _store.Save(
            DevelopPreset.Capture(
                DevelopParameters.Defaults with
                {
                    CameraProfileId = "absent-hash",
                    CameraProfileBytes = 4242,
                },
                DevelopPresetGroups.CameraProfile,
                "Elsewhere",
                DevelopPresetSourceKind.Any
            )
        );
        var vm = Browser(owner);
        port.Posts.Clear();

        vm.Apply(IndexOf(vm, "Elsewhere"));

        Assert.Equal("absent-hash", Assert.Single(port.Posts).CameraProfileId);
        Assert.Equal(4242, owner.Session.CameraProfileBytes);
        Assert.Null(owner.SelectedCameraProfile);
        Assert.Null(vm.Notice);
    }
}
