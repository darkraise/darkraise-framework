using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Editor.Panels;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

public sealed class DevelopPanelViewModelOwnershipTests
{
    private static DevelopParameters Look(double vibrance) =>
        DevelopParameters.Defaults with
        {
            Presence = new() { Vibrance = vibrance },
        };

    // The session starts at a value of its own rather than at Defaults, so "the session did not change"
    // is distinguishable from a Preview that adopted its argument AND from one that reset the session.
    [Fact]
    public void Preview_PostsWithoutChangingTheSessionValue()
    {
        var port = new RecordingDevelopPort();
        var vm = new DevelopPanelViewModel(port) { Vibrance = 7 };
        var session = vm.Session;
        port.Posts.Clear();

        vm.Preview(Look(50));

        Assert.Equal(Look(50), Assert.Single(port.Posts));
        Assert.Equal(session, vm.Session);
        Assert.Equal(7, vm.Session.Presence.Vibrance);
        Assert.Equal(7, vm.Vibrance);
    }

    // Asserts the LITERAL session value, not a post-hoc read of vm.Session: comparing the post against
    // vm.Session would also pass if Preview had wrongly adopted its argument, since both sides would
    // then read back as the previewed value.
    [Fact]
    public void Restore_PostsTheSessionValue()
    {
        var port = new RecordingDevelopPort();
        var vm = new DevelopPanelViewModel(port) { Vibrance = 7 };
        var session = vm.Session;
        vm.Preview(Look(50));
        port.Posts.Clear();

        vm.Restore();

        Assert.Equal(session, Assert.Single(port.Posts));
        Assert.Equal(7, Assert.Single(port.Posts).Presence.Vibrance);
    }

    // The failure the spec calls out as §1.4 fact 2: a restore that read port.Current would lose a
    // drag the adapter has not caught up to. This test is why Session exists at all.
    [Fact]
    public void Restore_AfterASliderDragThePortHasNotCaughtUpTo_PostsTheDraggedValue()
    {
        var port = new RecordingDevelopPort { TrackCurrent = false };
        var vm = new DevelopPanelViewModel(port) { Vibrance = 42 };
        vm.Preview(Look(-90));
        port.Posts.Clear();

        vm.Restore();

        Assert.Equal(42, Assert.Single(port.Posts).Presence.Vibrance);
    }

    [Fact]
    public void Adopt_PostsOnceAndBecomesTheSessionValue()
    {
        var port = new RecordingDevelopPort();
        var vm = new DevelopPanelViewModel(port);

        vm.Adopt(Look(33));

        Assert.Single(port.Posts);
        Assert.Equal(33, vm.Session.Presence.Vibrance);
        Assert.Equal(33, vm.Vibrance);
    }

    [Fact]
    public void Adopt_RaisesPropertyChangedForTheSlidersItMoved()
    {
        var port = new RecordingDevelopPort();
        var vm = new DevelopPanelViewModel(port);
        List<string?> raised = [];
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.Adopt(DevelopParameters.Defaults with { Tone = new() { ExposureEv = 2 } });

        Assert.Contains(nameof(DevelopPanelViewModel.ExposureEv), raised);
    }

    [Fact]
    public void RestoreApplied_PutsBackTheParametersFromBeforeTheLastAdopt()
    {
        var port = new RecordingDevelopPort();
        var vm = new DevelopPanelViewModel(port) { Vibrance = 12 };
        var before = vm.Session;
        vm.Adopt(Look(77));
        port.Posts.Clear();

        Assert.True(vm.CanRestoreApplied);
        Assert.True(vm.RestoreApplied());

        Assert.Equal(before, vm.Session);
        Assert.Equal(12, vm.Session.Presence.Vibrance);
        Assert.Equal(12, Assert.Single(port.Posts).Presence.Vibrance);
        Assert.False(vm.CanRestoreApplied);
    }

    // Adopt must post even when the result equals the session's own parameters, because a hover
    // preview may be standing on the canvas and is by definition a value the session does not hold.
    // Without this, applying a preset that changes nothing would leave the HOVERED picture on screen.
    [Fact]
    public void Adopt_WithAValueEqualToTheSession_StillPosts()
    {
        var port = new RecordingDevelopPort();
        var vm = new DevelopPanelViewModel(port) { Vibrance = 5 };
        var session = vm.Session;
        vm.Preview(Look(99));
        port.Posts.Clear();

        vm.Adopt(session);

        Assert.Equal(session, Assert.Single(port.Posts));
        Assert.Equal(5, Assert.Single(port.Posts).Presence.Vibrance);
    }

    [Fact]
    public void RestoreApplied_WithNothingApplied_IsFalseAndPostsNothing()
    {
        var port = new RecordingDevelopPort();
        var vm = new DevelopPanelViewModel(port);
        port.Posts.Clear();

        Assert.False(vm.CanRestoreApplied);
        Assert.False(vm.RestoreApplied());
        Assert.Empty(port.Posts);
    }

    // One level, not a stack: FR-DEV-04 asks that applying be one undo step, not that the session grow
    // a parameter history.
    [Fact]
    public void RestoreApplied_IsOneLevelOnly()
    {
        var port = new RecordingDevelopPort();
        var vm = new DevelopPanelViewModel(port);
        vm.Adopt(Look(10));
        vm.Adopt(Look(20));

        Assert.True(vm.RestoreApplied());
        Assert.Equal(10, vm.Session.Presence.Vibrance);
        Assert.False(vm.CanRestoreApplied);
    }

    // v0.32, D76: the slot lives only until the next develop change, so Undo cannot discard later work.
    [Fact]
    public void ASliderMoveAfterAPresetClosesTheUndoSlot()
    {
        var port = new RecordingDevelopPort();
        var vm = new DevelopPanelViewModel(port) { Vibrance = 12 };
        vm.Adopt(Look(77));
        Assert.True(vm.CanRestoreApplied);

        vm.ExposureEv = 0.5;

        Assert.False(vm.CanRestoreApplied);
        Assert.False(vm.RestoreApplied());
        Assert.Equal(0.5, vm.ExposureEv);
    }

    [Fact]
    public void ResetAfterAPresetClosesTheUndoSlotToo()
    {
        var vm = new DevelopPanelViewModel(new RecordingDevelopPort());
        vm.Adopt(Look(77));

        vm.Reset();

        Assert.False(vm.CanRestoreApplied);
    }

    [Fact]
    public void RestoreAppliedAndReset_RaiseTheSectionSwitches()
    {
        var vm = new DevelopPanelViewModel(new RecordingDevelopPort());
        vm.SetSectionEnabled(DevelopSections.Tone, enabled: false);
        List<string?> raised = [];
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        Assert.True(vm.RestoreApplied());

        Assert.Contains(DevelopPanelViewModel.SectionsPropertyName, raised);
        Assert.True(vm.IsSectionEnabled(DevelopSections.Tone));

        vm.SetSectionEnabled(DevelopSections.Hsl, enabled: false);
        raised.Clear();

        vm.Reset();

        Assert.Contains(DevelopPanelViewModel.SectionsPropertyName, raised);
        Assert.True(vm.IsSectionEnabled(DevelopSections.Hsl));
    }
}
