namespace Darkraise.Win32UI.Tests;

using Darkraise.DependencyInjection;
using Darkraise.Win32UI.Application;

[Collection("MessageLoop")]
public class DarkraiseApplicationTeardownTests
{
    private sealed class CountingApp : DarkraiseApplication
    {
        public int DisposeCalls;

        protected override void ConfigureServices(IServiceRegistry services) { }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                DisposeCalls++;
            base.Dispose(disposing);
        }
    }

    [Fact]
    public void ReleaseApplication_DisposesTheApplicationOnce()
    {
        var app = new CountingApp();

        app.ReleaseApplication(instanceGuard: null);

        Assert.Equal(1, app.DisposeCalls);
    }

    [Fact]
    public void Dispose_AfterTheRunReleasedTheApplication_IsHarmless()
    {
        var app = new CountingApp();
        app.ReleaseApplication(instanceGuard: null);

        var thrown = Record.Exception(app.Dispose);

        Assert.Null(thrown);
        Assert.Equal(2, app.DisposeCalls);
    }
}
