namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Xunit;

public sealed class TrayIconTests
{
    [Fact]
    public void DisposedIconsCannotAllocateNewNativeResources()
    {
        var tray = new TrayIcon((_, _) => true);
        tray.Dispose();
        Assert.Throws<ObjectDisposedException>(() => tray.Icon = null);
        Assert.Throws<ObjectDisposedException>(() => tray.Tooltip = "updated");
        Assert.Throws<ObjectDisposedException>(tray.Refresh);
    }

    [Fact]
    public void NativeTextTruncationPreservesSurrogatePairs()
    {
        char[] text = new char[4];
        TrayIcon.CopyString(text.AsSpan(0, 3), "a👩b");
        Assert.Equal("a", new string(text).TrimEnd('\0'));
        TrayIcon.CopyString(text, "a👩b");
        Assert.Equal("a👩", new string(text).TrimEnd('\0'));
    }

    [Fact]
    public void FailedRegistrationNeverClaimsTheIconIsVisible()
    {
        using var tray = new TrayIcon((_, _) => false);
        Assert.False(tray.TryShow());
        Assert.False(tray.Visible);
        Assert.Throws<InvalidOperationException>(tray.Show);
    }

    [Fact]
    public void RepeatedShowHideAndDisposeKeepOneRegistration()
    {
        var commands = new List<uint>();
        var tray = new TrayIcon(
            (command, _) =>
            {
                commands.Add(command);
                return true;
            }
        );
        Assert.True(tray.TryShow());
        tray.Show();
        tray.Hide();
        tray.Hide();
        tray.Show();
        tray.Dispose();
        tray.Dispose();
        Assert.Equal(new uint[] { 0, 1, 2, 0, 2 }, commands);
        Assert.False(tray.Visible);
        Assert.Throws<ObjectDisposedException>(() => tray.TryShow());
    }

    [Fact]
    public void ExplorerRecoveryReportsFailureSoTheAppCanRestoreItsWindow()
    {
        bool accept = true;
        int failures = 0;
        var commands = new List<uint>();
        using var tray = new TrayIcon(
            (command, _) =>
            {
                commands.Add(command);
                return accept;
            }
        );
        tray.RegistrationFailed += () => failures++;
        tray.Show();
        accept = false;
        tray.TaskbarCreatedForTest();
        Assert.False(tray.Visible);
        Assert.Equal(1, failures);
        Assert.Equal(new uint[] { 0, 0 }, commands);
        accept = true;
        Assert.True(tray.TryShow());
    }

    [Fact]
    public void VisibleUpdateFailureAndFailedRemovalRemainObservable()
    {
        bool accept = true;
        int failures = 0;
        using var tray = new TrayIcon((_, _) => accept);
        tray.RegistrationFailed += () => failures++;
        tray.Show();
        accept = false;
        Assert.False(tray.TryHide());
        Assert.True(tray.Visible);
        tray.Tooltip = "updated";
        Assert.False(tray.Visible);
        Assert.Equal(1, failures);
    }
}
