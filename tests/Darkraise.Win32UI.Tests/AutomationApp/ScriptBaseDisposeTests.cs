using Darkraise.Win32UI.AutomationApp;
using Darkraise.Win32UI.AutomationApp.Script;

namespace Darkraise.Win32UI.Tests.AutomationApp;

public class ScriptBaseDisposeTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private sealed class WaitingScript : ScriptBase
    {
        private readonly string _name = $"DisposeTest-{Guid.NewGuid():N}";

        public ManualResetEventSlim BodyEntered { get; } = new();
        public ManualResetEventSlim Go { get; } = new();
        public ManualResetEventSlim Released { get; } = new();
        public ManualResetEventSlim BodyReturned { get; } = new();
        public Exception? BodyFailure { get; private set; }

        // What the body does once it starts: wait for cancellation (the default), dispose the script from inside
        // its own body, or ignore cancellation until Released is set.
        public string Mode { get; init; } = "wait";

        protected override string GetScriptName() => _name;

        protected override Resolution[] SupportedResolutions => [];

        public void TouchLogger() => Logger.Info("touched");

        protected override void InnerRun()
        {
            BodyEntered.Set();
            try
            {
                switch (Mode)
                {
                    case "self-dispose":
                        Go.Wait(Patience);
                        Dispose();
                        break;
                    case "ignore":
                        Released.Wait(Patience);
                        break;
                    default:
                        while (!Token.IsCancellationRequested)
                            Wait(20);
                        break;
                }
            }
            catch (Exception ex)
            {
                BodyFailure = ex;
                throw;
            }
            finally
            {
                BodyReturned.Set();
            }
        }
    }

    [Fact]
    public void Dispose_WhileTheScriptIsRunning_StopsItAndDoesNotBreakItsBody()
    {
        using var script = new WaitingScript();
        using var stopped = new ManualResetEventSlim();
        StopReason? reason = null;
        script.OnStopped += (_, r) =>
        {
            reason = r;
            stopped.Set();
        };

        script.Start();
        Assert.True(script.BodyEntered.Wait(Patience));

        var exception = Record.Exception(script.Dispose);

        Assert.Null(exception);
        Assert.True(stopped.Wait(Patience));
        Assert.Null(script.BodyFailure);
        Assert.Equal(StopReason.Cancelled, reason);
    }

    [Fact]
    public void Dispose_Twice_DoesNotThrow()
    {
        using var script = new WaitingScript();
        script.Start();
        Assert.True(script.BodyEntered.Wait(Patience));

        script.Dispose();
        var exception = Record.Exception(script.Dispose);

        Assert.Null(exception);
    }

    [Fact]
    public void Dispose_OnAScriptThatNeverStarted_DoesNotThrow()
    {
        using var script = new WaitingScript();

        var exception = Record.Exception(script.Dispose);

        Assert.Null(exception);
    }

    [Fact]
    public void ExitScript_AfterDispose_DoesNotThrow_AndStillReportsTheExit()
    {
        using var script = new WaitingScript();
        ScriptExitCode? exited = null;
        script.OnExited += (_, code) => exited = code;
        script.Dispose();

        var exception = Record.Exception(() => script.ExitScript(ScriptExitCode.Manual));

        Assert.Null(exception);
        Assert.Equal(ScriptExitCode.Manual, exited);
    }

    // Cancelling as the status turns Running stops the token before Task.Run starts the body, so the inner task is
    // cancelled without ever running.
    [Fact]
    public void ExitScript_WhenTheTaskWasCancelledBeforeItRan_DoesNotThrow()
    {
        using var script = new WaitingScript();
        script.OnStatusChanged += (_, status) =>
        {
            if (status == ScriptStatus.Running)
                script.StopScript();
        };
        script.Start();

        var exception = Record.Exception(() => script.ExitScript(ScriptExitCode.Manual));

        Assert.Null(exception);
        Assert.False(script.BodyEntered.IsSet);
    }

    [Fact]
    public void Dispose_FromTheScriptsOwnBody_Returns()
    {
        using var script = new WaitingScript { Mode = "self-dispose" };
        script.Start();
        Assert.True(script.BodyEntered.Wait(Patience));

        script.Go.Set();

        Assert.True(script.BodyReturned.Wait(Patience), "the body's own Dispose waited on the body");
        Assert.Null(script.BodyFailure);
    }

    [Fact]
    public void Dispose_WhenTheBodyIgnoresCancellation_ReturnsAfterTheBound()
    {
        var script = new WaitingScript { Mode = "ignore" };
        try
        {
            script.Start();
            Assert.True(script.BodyEntered.Wait(Patience));

            var disposing = new Thread(script.Dispose) { IsBackground = true };
            disposing.Start();

            Assert.True(
                disposing.Join(ScriptBase.TeardownWait + TimeSpan.FromSeconds(10)),
                "Dispose waited for a body that ignores cancellation"
            );
        }
        finally
        {
            script.Released.Set();
            script.Dispose();
        }
    }

    [Fact]
    public void Dispose_ReleasesTheLogger()
    {
        using var script = new WaitingScript();
        script.TouchLogger();

        script.Dispose();

        Assert.False(script.HasLoggerForTest);
    }

    [Fact]
    public void Logger_AfterTeardown_IsNotRecreated()
    {
        using var script = new WaitingScript();
        script.Dispose();

        script.TouchLogger();

        Assert.False(script.HasLoggerForTest);
    }

    [Fact]
    public void BodyThreadId_IsResetWhenTheBodyEnds()
    {
        var script = new WaitingScript();
        try
        {
            script.Start();
            Assert.True(script.BodyEntered.Wait(Patience));

            script.Dispose();

            Assert.Equal(-1, script.BodyThreadIdForTest);
        }
        finally
        {
            script.Dispose();
        }
    }
}
