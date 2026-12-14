namespace Darkraise.Win32UI.Tests.SizeLayout;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// The authored-size operation (K2): <see cref="Control.SetAuthoredWidth"/> and <see cref="Control.SetAuthoredHeight"/>
/// do exactly what the public setters did, report whether the authored size or the explicit flag changed, and request
/// no layout.
/// </summary>
[Collection("ThemeManager")]
public class AuthoredSizeTests
{
    public AuthoredSizeTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private sealed class Probe : Control
    {
        public int AuthoredW => AuthoredWidth;
        public int AuthoredH => AuthoredHeight;
    }

    // start: "unset" (never assigned), "explicit" (assigned through the public setter) or "arranged" (only arranged).
    public static TheoryData<string, int, int, bool> Rows =>
        new()
        {
            { "unset", 0, 120, true },
            { "explicit", 120, 120, false },
            { "explicit", 120, 80, true },
            { "explicit", 120, 0, true },
            { "arranged", 120, 120, true },
        };

    private static Probe Start(string start, int value)
    {
        var probe = new Probe();
        switch (start)
        {
            case "explicit":
                probe.Width = value;
                probe.Height = value;
                break;
            case "arranged":
                probe.ArrangeOverride(new Rectangle(0, 0, value, value));
                Assert.False(probe.HasExplicitWidth);
                Assert.False(probe.HasExplicitHeight);
                Assert.Equal(value, probe.Width);
                Assert.Equal(value, probe.Height);
                break;
        }
        return probe;
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public void SetAuthoredWidth_does_what_the_setter_did(string start, int startValue, int assigned, bool changed)
    {
        var twin = Start(start, startValue);
        var probe = Start(start, startValue);

        twin.Width = assigned;
        bool result = probe.SetAuthoredWidth(assigned);

        Assert.Equal(changed, result);
        Assert.Equal(twin.Width, probe.Width);
        Assert.Equal(twin.HasExplicitWidth, probe.HasExplicitWidth);
        Assert.Equal(twin.AuthoredW, probe.AuthoredW);
        Assert.Equal(assigned, probe.AuthoredW);
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public void SetAuthoredHeight_does_what_the_setter_did(string start, int startValue, int assigned, bool changed)
    {
        var twin = Start(start, startValue);
        var probe = Start(start, startValue);

        twin.Height = assigned;
        bool result = probe.SetAuthoredHeight(assigned);

        Assert.Equal(changed, result);
        Assert.Equal(twin.Height, probe.Height);
        Assert.Equal(twin.HasExplicitHeight, probe.HasExplicitHeight);
        Assert.Equal(twin.AuthoredH, probe.AuthoredH);
        Assert.Equal(assigned, probe.AuthoredH);
    }

    [Fact]
    public void The_public_setters_request_when_the_authored_size_changes()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var host = new CountingHost { Layout = new StackLayout(Orientation.Vertical) };
        var child = new Panel();
        host.Add(child);
        Assert.True(child.IsVisualNode);

        child.Width = 150;
        Assert.Equal(1, PendingHostLayout.CountersForTest.Recorded);
        child.Height = 40;
        Assert.Equal(2, PendingHostLayout.CountersForTest.Recorded);

        child.Width = 150;
        child.Height = 40;
        Assert.Equal(2, PendingHostLayout.CountersForTest.Recorded);

        Assert.True(child.SetAuthoredWidth(160));
        Assert.Equal(2, PendingHostLayout.CountersForTest.Recorded);
        Assert.Equal(1, scope.PendingCount);
    }

    [Fact]
    public void Sidebar_snap_and_ticks_keep_the_authored_width()
    {
        var snapped = new Sidebar { TransitionDuration = TimeSpan.Zero };
        snapped.IsCollapsed = true;
        Assert.Equal(snapped.CollapsedWidth, snapped.Width);
        Assert.True(snapped.HasExplicitWidth);

        var animated = new Sidebar { ForceAnimateForTests = true };
        animated.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(animated);
        animated.ArrangeOverride(new Rectangle(0, 0, animated.Width, 600));
        animated.IsCollapsed = true;
        Assert.NotEqual(animated.CollapsedWidth, animated.Width); // the tween is armed, not snapped
        var ticks = (IFrameTickable)animated;
        for (int i = 0; i < 100 && animated.Width != animated.CollapsedWidth; i++)
            ticks.OnFrameTick(60f);
        Assert.Equal(animated.CollapsedWidth, animated.Width);
        Assert.True(animated.HasExplicitWidth);
    }
}
