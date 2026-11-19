namespace Darkraise.Win32UI.Tests;

using Darkraise.DependencyInjection;
using Darkraise.Win32UI.Application;

/// <summary>Ruling 1: Windows ending the session is a clean exit, so an application hears of it once.</summary>
public class SessionEndingTests
{
    sealed class App : DarkraiseApplication
    {
        protected override void ConfigureServices(IServiceRegistry services) { }
    }

    [Fact]
    public void EndSession_RaisesSessionEnding_OnlyWhenTheSessionReallyEnds_AndOnce()
    {
        using var app = new App();
        var raised = 0;
        app.SessionEnding += () => raised++;

        app.EndSessionForTest(ending: false);
        Assert.Equal(0, raised);

        app.EndSessionForTest(ending: true);
        app.EndSessionForTest(ending: true);
        Assert.Equal(1, raised);
    }
}
