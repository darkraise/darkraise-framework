namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// A popover's <see cref="Popover.Target"/> subscribes to the trigger's Click by default and
/// toggles on it. A host that ALSO drives open/close from that same button therefore gets two
/// toggles per click, and the net effect is zero — the popover opens and shuts inside one dispatch
/// and is never seen.
/// <para>
/// This is not hypothetical: the command palette shipped that way. It looked like an alt-tab defect
/// because the first click of a process works by accident — the popover is built lazily inside that
/// click, so its subscription lands after the delegate snapshot the invocation is already walking —
/// and every close path after it (Escape, running an entry, clicking outside, the app losing focus)
/// then left the button unable to reopen it.
/// </para>
/// </summary>
[Collection("ThemeManager")]
public class PopoverTriggerToggleTests
{
    public PopoverTriggerToggleTests() => ThemeManager.Initialize();

    private sealed class ClickableButton : Button
    {
        public void ClickForTest() => OnClick();
    }

    private static (ClickableButton Button, Popover Popover) HostDrivenPalette(bool attachTriggerEvents)
    {
        var button = new ClickableButton { Text = "Commands" };

        // ORDER IS LOAD-BEARING, and it is the order the shell actually has. The host subscribes
        // when it builds its title bar; the popover is built lazily on the first click and only
        // then assigns Target, so the popover's own handler runs SECOND and closes what the host
        // just opened. Subscribing the other way round hides the defect: the popover would open
        // first and the host's "IsOpen = true" would be a no-op.
        Popover? built = null;
        button.Click += () =>
        {
            built ??= new Popover
            {
                Target = button,
                AttachTriggerEvents = attachTriggerEvents,
                Content = new Panel { Width = 100, Height = 100 },
                HwndFreeOpenForTest = true,
            };
            built.IsOpen = true;
        };

        // Force the lazy build so the caller sees the same popover the second click will, exactly
        // as the shell's first click builds it and every later click reuses it.
        button.ClickForTest();
        built!.IsOpen = false;
        return (button, built);
    }

    [Fact]
    public void AttachingTriggerEventsAndAlsoDrivingItFromTheHost_OpensThenClosesInOneClick()
    {
        var (button, popover) = HostDrivenPalette(attachTriggerEvents: true);

        button.ClickForTest();

        // Two subscribers, two toggles, net zero. This is the defect, pinned so nobody reintroduces
        // it by handing a popover its own trigger while the host still opens it.
        Assert.False(popover.IsOpen);
    }

    [Fact]
    public void PositioningOnlyTarget_LetsTheHostOpenIt()
    {
        var (button, popover) = HostDrivenPalette(attachTriggerEvents: false);

        button.ClickForTest();

        Assert.True(popover.IsOpen);
    }

    [Fact]
    public void PositioningOnlyTarget_DoesNotCloseWhatTheHostJustOpened()
    {
        var (button, popover) = HostDrivenPalette(attachTriggerEvents: false);
        int closed = 0;
        popover.Closed += () => closed++;

        button.ClickForTest();

        // The sharpest half: the host's open must not be followed by a close nobody asked for.
        Assert.Equal(0, closed);
    }

    [Fact]
    public void PositioningOnlyTarget_StillKeepsTheTargetForAnchoring()
    {
        var (button, popover) = HostDrivenPalette(attachTriggerEvents: false);

        // Paired positive: turning the click subscription off must not detach the target, or the
        // popover would lose its placement, owner resolution and Esc focus return with it.
        Assert.Same(button, popover.Target);
    }
}
