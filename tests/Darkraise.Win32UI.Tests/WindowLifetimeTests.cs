namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class WindowLifetimeTests
{
    public WindowLifetimeTests() => ThemeManager.Initialize();

    [Theory]
    [InlineData(ShutdownMode.OnLastWindowClose, false, 0, true)]
    [InlineData(ShutdownMode.OnLastWindowClose, true, 0, true)]
    [InlineData(ShutdownMode.OnLastWindowClose, false, 1, false)]
    [InlineData(ShutdownMode.OnMainWindowClose, true, 3, true)]
    [InlineData(ShutdownMode.OnMainWindowClose, false, 0, false)]
    [InlineData(ShutdownMode.OnExplicitShutdown, true, 0, false)]
    [InlineData(ShutdownMode.OnExplicitShutdown, false, 0, false)]
    public void ShouldExitAfterClose_FollowsPolicy(ShutdownMode mode, bool wasMain, int remaining, bool expected)
    {
        Assert.Equal(expected, Window.ShouldExitAfterClose(mode, wasMain, remaining));
    }

    [Fact]
    public void Registry_SignalsExit_OnlyWhenLastWindowCloses()
    {
        var main = new Window();
        var secondary = new Window();
        try
        {
            main.RegisterShown();
            secondary.RegisterShown();

            Assert.Same(main, Window.MainWindow);

            // Closing the secondary window must NOT exit the app.
            Assert.False(Window.NotifyWindowDestroyed(secondary));

            // Closing the last (main) window exits.
            Assert.True(Window.NotifyWindowDestroyed(main));
        }
        finally
        {
            Window.MainWindow = null;
        }
    }

    [Fact]
    public void Registry_OnMainWindowClose_ExitsWhenMainCloses_EvenWithOthersOpen()
    {
        var previous = Window.ShutdownMode;
        Window.ShutdownMode = ShutdownMode.OnMainWindowClose;
        var main = new Window();
        var secondary = new Window();
        try
        {
            main.RegisterShown();
            secondary.RegisterShown();

            Assert.True(Window.NotifyWindowDestroyed(main));
            Assert.False(Window.NotifyWindowDestroyed(secondary));
        }
        finally
        {
            Window.ShutdownMode = previous;
            Window.MainWindow = null;
        }
    }

    [Fact]
    public void Registry_OnExplicitShutdown_NeverAutoExits()
    {
        var previous = Window.ShutdownMode;
        Window.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var window = new Window();
        try
        {
            window.RegisterShown();
            Assert.False(Window.NotifyWindowDestroyed(window));
        }
        finally
        {
            Window.ShutdownMode = previous;
            Window.MainWindow = null;
        }
    }

    [Fact]
    public void ModalDialogs_DoNotParticipateInShutdown()
    {
        Assert.True(new Window().ParticipatesInShutdown);
        Assert.False(new WindowDialog().ParticipatesInShutdown);
    }
}
