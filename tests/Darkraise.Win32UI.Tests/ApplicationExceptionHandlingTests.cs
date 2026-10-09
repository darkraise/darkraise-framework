namespace Darkraise.Win32UI.Tests;

using Darkraise.DependencyInjection;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Core;

[Collection("MessageLoop")]
public class ApplicationExceptionHandlingTests
{
    private sealed class HandlingApp : DarkraiseApplication
    {
        public Exception? Seen;

        protected override void ConfigureServices(IServiceRegistry services) { }

        protected override bool OnUnhandledException(Exception exception)
        {
            Seen = exception;
            return true;
        }
    }

    [Fact]
    public async Task FaultedRootActivation_RoutesToDispatchExceptionHandler()
    {
        var seen = new List<Exception>();
        EventHandler<DispatchExceptionEventArgs> handler = (_, e) =>
        {
            seen.Add(e.Exception);
            e.Handled = true;
        };
        MessageLoop.UnhandledDispatchException += handler;
        try
        {
            var faulted = Task.FromException(new InvalidOperationException("activation boom"));

            await ApplicationBootstrapper.ObserveActivation(faulted);
            MessageLoop.ProcessInvokeQueue();

            var ex = Assert.Single(seen);
            Assert.Equal("activation boom", ex.Message);
        }
        finally
        {
            MessageLoop.UnhandledDispatchException -= handler;
        }
    }

    [Fact]
    public void OnUnhandledException_ReceivesDispatchExceptions_AndCanSwallowThem()
    {
        var app = new HandlingApp();
        app.WireExceptionHandling();
        try
        {
            MessageLoop.BeginInvoke(() => throw new InvalidOperationException("routed"));

            MessageLoop.ProcessInvokeQueue();

            Assert.IsType<InvalidOperationException>(app.Seen);
            MessageLoop.RethrowPendingDispatchException(); // swallowed by the app — nothing pending
        }
        finally
        {
            app.UnwireExceptionHandling();
        }
    }
}
