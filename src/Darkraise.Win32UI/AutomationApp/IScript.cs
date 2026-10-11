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

    void ExitScript(ScriptExitCode exitCode);
    Task Pause();
    void ResumeScript();
    void Start(ScriptOptions? options = null);
    void StopScript();
}
