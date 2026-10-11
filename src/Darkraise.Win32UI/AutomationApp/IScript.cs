using Darkraise.Win32UI.AutomationApp.Script;

namespace Darkraise.Win32UI.AutomationApp;

public interface IScript
{
    int CurrentAttempt { get; }
    bool IsRunning { get; }
    ScriptStatus Status { get; }
    string StatusDetails { get; }

    event EventHandler<ScriptExitCode>? OnExited;
    event EventHandler<StopReason>? OnStopped;
    event EventHandler<StopReason>? OnStopping;
    event EventHandler<ScriptStatus>? OnStatusChanged;

    /// <summary>Stops the script if it runs, releases its triggers and raises <see cref="OnExited"/>.</summary>
    void ExitScript(ScriptExitCode exitCode);
    Task Pause();

    /// <summary>Resumes a paused script.</summary>
    void ResumeScript();
    void Start(ScriptOptions? options = null);

    /// <summary>Asks the running script to stop.</summary>
    void StopScript();
}
