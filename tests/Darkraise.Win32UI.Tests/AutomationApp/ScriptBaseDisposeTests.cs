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
        public Exception? BodyFailure { get; private set; }

        protected override string GetScriptName() => _name;

        protected override Resolution[] SupportedResolutions => [];

        protected override void InnerRun()
        {
            BodyEntered.Set();
            try
            {
                while (!Token.IsCancellationRequested)
                    Wait(20);
            }
            catch (Exception ex)
            {
                BodyFailure = ex;
                throw;
            }
        }
    }

    [Fact]
    public void Dispose_WhileTheScriptIsRunning_StopsItAndDoesNotBreakItsBody()
    {
        var script = new WaitingScript();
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
        var script = new WaitingScript();
        script.Start();
        Assert.True(script.BodyEntered.Wait(Patience));

        script.Dispose();
        var exception = Record.Exception(script.Dispose);

        Assert.Null(exception);
    }

    [Fact]
    public void Dispose_OnAScriptThatNeverStarted_DoesNotThrow()
    {
        var script = new WaitingScript();

        var exception = Record.Exception(script.Dispose);

        Assert.Null(exception);
    }
}
