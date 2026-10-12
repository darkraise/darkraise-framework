using System.Diagnostics;
using System.Globalization;
using System.Text;
using Darkraise.DependencyInjection;
using Darkraise.Win32UI.Automation;
using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Triggers;
using Darkraise.Win32UI.Automation.Windows;
using Darkraise.Win32UI.AutomationApp.Logging;
using Darkraise.Win32UI.AutomationApp.Notifications;
using Darkraise.Win32UI.AutomationApp.Script;

namespace Darkraise.Win32UI.AutomationApp;

public abstract partial class ScriptBase : DarkraisePropertyChangedBase, IDisposable
{
    #region Abstract Members

    protected abstract string GetScriptName();
    protected abstract void InnerRun();
    protected abstract Resolution[] SupportedResolutions { get; }

    #endregion

    #region Private Fields

    private readonly TriggerManager _triggers = new();
    private Task<ScriptRunResult>? _innerTask;
    private bool _disposed;

    /// <summary>How long Dispose and ExitScript wait for a body that ignores cancellation before releasing what the script owns.</summary>
    internal static readonly TimeSpan TeardownWait = TimeSpan.FromSeconds(5);

    private int _bodyThreadId = -1;

    internal bool HasLoggerForTest => _logger is not null;

    internal int BodyThreadIdForTest => _bodyThreadId;

    private readonly InterruptionTokenSource _interruptionTokenSource = new();

    /// <summary>The options of the current run.</summary>
    protected ScriptOptions Options { get; set; } = new();

    private readonly DebounceDispatcher _debouncer = new(50);
    private ScriptLogger? _logger;
    private bool _loggerReleased;
    private IEnumerable<IScriptNotifier>? _notifiers;
    private string _statusText = string.Empty;

    #endregion

    /// <summary>Stops a running script, waits up to <see cref="TeardownWait"/> for it to end, then releases its triggers, interruption token source and logger.</summary>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Releases what the script owns when <paramref name="disposing"/> is true.</summary>
    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
            Teardown();
    }

    // Stops a running body, waits for it unless this is the body's own thread, then releases the triggers, the
    // interruption token source and the logger. Runs once; later calls return at once.
    private void Teardown()
    {
        if (_disposed)
            return;
        _disposed = true;

        // Not StopScript: it returns early after _disposed is set.
        if (IsRunning)
        {
            if (_interruptionTokenSource.IsPaused)
                ResumeScript();
            _interruptionTokenSource.Cancel();
        }
        WaitForBody();

        _triggers.Dispose();
        _interruptionTokenSource.Dispose();
        _loggerReleased = true;
        _logger?.Dispose();
        _logger = null;
    }

    private void WaitForBody()
    {
        var task = _innerTask;
        if (task is null || task.IsCompleted || Environment.CurrentManagedThreadId == _bodyThreadId)
            return;
        try
        {
            if (!task.Wait(TeardownWait))
                Logger.Warn(
                    $"The script did not stop within {TeardownWait.TotalSeconds:0} s of cancellation; releasing it anyway."
                );
        }
        catch (AggregateException)
        {
            // A body that faulted or was cancelled has already reported that through its continuation.
        }
    }

    #region Protected Fields

    protected ScriptLogger Logger
    {
        // After teardown has released the logger, a body that outlived TeardownWait, or the stop continuation, may
        // still log; a new real logger would hold a file handle nothing releases.
        get
        {
            return _loggerReleased ? ScriptLogger.CreateSilent(GetScriptName()) : (_logger ??= new ScriptLogger(GetScriptName()));
        }
    }

    protected WindowHandle Hwnd { get; set; }
    protected InterruptionToken Token => _interruptionTokenSource.Token;

    /// <summary>True until the first run has completed.</summary>
    protected bool IsFirstRun { get; set; } = true;
    protected string ResolutionKey { get; set; } = string.Empty;

    #endregion

    #region Public Properties

    public string StatusText
    {
        get => _statusText;
        private set
        {
            if (Set(ref _statusText, value, nameof(StatusText)))
                OnStatusTextChanged?.Invoke(this, value);
        }
    }

    public event EventHandler<string>? OnStatusTextChanged;

    #endregion

    public ScriptBase()
    {
        Trace.WriteLine($"ScriptBase constructor called.");
        _debouncer.Debounce(PopulateStatusText);
        SetupTriggers();
    }

    public void SetNotifiers(IEnumerable<IScriptNotifier> notifiers)
    {
        _notifiers = notifiers;
    }

    #region Virtual Methods

    protected virtual WindowHandle InitializeHwnd() => default;

    #endregion

    #region Private Methods

    private void RunScript()
    {
        InnerRun();
        if (IsFirstRun)
            IsFirstRun = false;
    }

    private void StartLoop(int loopCount)
    {
        do
        {
            CurrentAttempt++;
            RunScript();
            if (CurrentAttempt < loopCount)
                WaitForLoopInterval();
        } while (CurrentAttempt < loopCount);
    }

    private void StartInfinityLoop()
    {
        while (true)
        {
            CurrentAttempt++;
            Logger.Debug($"Loop attempt: {CurrentAttempt}");
            RunScript();
            WaitForLoopInterval();
        }
    }

    private void StartDurationLoop()
    {
        var duration = TimeSpan.FromSeconds(Options.LoopDuration);
        var startTime = DateTime.Now;
        while (DateTime.Now - startTime < duration)
        {
            CurrentAttempt++;
            RunScript();
            WaitForLoopInterval();
        }
    }

    private void WaitForLoopInterval()
    {
        if (Options.LoopInterval > 0)
            Wait(Options.LoopInterval * 1000);
    }

    private void Reset()
    {
        _interruptionTokenSource.Reset();
        CurrentAttempt = 0;
        Status = ScriptStatus.Standby;
        StatusDetails = string.Empty;
    }

    private void StartInnerTask()
    {
        Reset();
        Status = ScriptStatus.Running;
        _innerTask = Task.Run(
            () =>
            {
                _bodyThreadId = Environment.CurrentManagedThreadId;
                try
                {
                    if (Options.LoopType == LoopType.Infinity)
                        StartInfinityLoop();
                    else if (Options.LoopType == LoopType.Count && Options.LoopCount > 0)
                        StartLoop(Math.Max(1, Options.LoopCount));
                    else if (Options.LoopType == LoopType.Until && Options.LoopDuration > 0)
                        StartDurationLoop();
                    else
                        RunScript();

                    if (_interruptionTokenSource.IsCancellationRequested)
                        return new ScriptRunResult { StopReason = StopReason.Cancelled };

                    return new ScriptRunResult { StopReason = StopReason.Completed };
                }
                catch (OperationCanceledException)
                {
                    Logger.Warn("Script cancelled");
                    return new ScriptRunResult { StopReason = StopReason.Cancelled };
                }
                catch (AutomationException auEx)
                {
                    var message = $"Expected AutomationException while executing script [{GetScriptName()}].";
                    Logger.Error(auEx, message);
                    return new ScriptRunResult { StopReason = StopReason.Failed, Details = $"{message}\r\n{auEx.Message}" };
                }
                catch (Exception ex)
                {
                    var message = $"Unexpected Exception while executing script [{GetScriptName()}].";
                    Logger.Error(ex, message);
                    return new ScriptRunResult { StopReason = StopReason.Failed, Details = $"{message}\r\n{ex.Message}" };
                }
                finally
                {
                    _bodyThreadId = -1;
                }
            },
            _interruptionTokenSource.CancellationToken
        );
        // Reading t.Result on a task that was cancelled before it ever ran throws
        // TaskCanceledException inside the continuation, so ProcessStop never runs and the
        // script stays reported as Running forever. Handle every completion state instead.
        _innerTask.ContinueWith(
            t =>
                ProcessStop(
                    t.Status switch
                    {
                        TaskStatus.RanToCompletion => t.Result,
                        TaskStatus.Canceled => new ScriptRunResult { StopReason = StopReason.Cancelled },
                        _ => new ScriptRunResult
                        {
                            StopReason = StopReason.Failed,
                            Details = t.Exception?.GetBaseException().Message ?? "Script faulted.",
                        },
                    }
                ),
            CancellationToken.None,
            TaskContinuationOptions.None,
            TaskScheduler.Default
        );
    }

    private void SetupTriggers()
    {
        _triggers.AddHotkey(
            KeyCode.P,
            ModifierKeys.Ctrl,
            () =>
            {
                switch (_status)
                {
                    case ScriptStatus.Running:
                        Pause();
                        break;
                    case ScriptStatus.Paused:
                        ResumeScript();
                        break;
                    case ScriptStatus.Standby:
                    case ScriptStatus.Stopped:
                        StartInnerTask();
                        break;
                }
            }
        );

        _triggers.AddHotkey(
            KeyCode.Q,
            ModifierKeys.Ctrl,
            () =>
            {
                if (IsRunning)
                    StopScript();
            }
        );

        _triggers.AddHotkey(
            KeyCode.X,
            ModifierKeys.Ctrl,
            () =>
            {
                if (Status != ScriptStatus.Stopping)
                    ExitScript(ScriptExitCode.Manual);
            }
        );

        _triggers.RunAsync();
    }

    private void PopulateStatusText()
    {
        var statusBuilder = new StringBuilder();
        statusBuilder.Append('[').Append(GetScriptName()).Append(']').Append(" - ").Append(Status);

        if (CurrentAttempt > 0 && IsRunning)
        {
            statusBuilder.Append(" | ").Append(CurrentAttempt);
            if (Options.LoopType == LoopType.Count && Options.LoopCount > 0)
                statusBuilder.Append(" of ").Append(Options.LoopCount);
            statusBuilder.Append(" | ");
        }

        switch (Status)
        {
            case ScriptStatus.Running:
                statusBuilder.Append(". Ctrl+P to Pause. Ctrl+Q to Stop. Ctrl+X to Exit");
                break;
            case ScriptStatus.Paused:
                statusBuilder.Append(". Ctrl+P to Resume. Ctrl+Q to Stop. Ctrl+X to Exit");
                break;
            case ScriptStatus.Standby:
            case ScriptStatus.Stopped:
                statusBuilder.Append(". Ctrl+P to Start. Ctrl+X to Exit");
                break;
            case ScriptStatus.Stopping:
                statusBuilder.Append(". Stopping...");
                break;
        }

        if (!string.IsNullOrEmpty(StatusDetails))
            statusBuilder.Append(" | ").Append(StatusDetails);

        StatusText = statusBuilder.ToString();
    }

    private void ProcessStop(ScriptRunResult runResult)
    {
        Status = ScriptStatus.Stopping;
        OnStopping?.Invoke(this, runResult.StopReason);

        if (_interruptionTokenSource.IsPaused)
            ResumeScript();

        if (Options.NotifyOnFinish && runResult.StopReason != StopReason.Cancelled && _notifiers != null)
        {
            var context = new ScriptNotificationContext
            {
                ScriptName = GetScriptName(),
                StopReason = runResult.StopReason,
                Details = BuildNotificationDetails(runResult),
            };
            foreach (var notifier in _notifiers)
            {
                try
                {
                    // Task.Run so the wait cannot deadlock against a captured synchronization
                    // context; scripts are routinely driven from a UI thread.
                    Task.Run(() => notifier.NotifyAsync(context)).GetAwaiter().GetResult();
                }
                catch (Exception ex)
                {
                    Logger.Error(ex, $"Failed to send notification via {notifier.GetType().Name}");
                }
            }
        }

        Status = ScriptStatus.Stopped;
        Logger.Debug($"Script {GetScriptName()} stopped with reason {runResult.StopReason}");
        Logger.Dispose();
        _logger = null;

        OnStopped?.Invoke(this, runResult.StopReason);
    }

    private string BuildNotificationDetails(ScriptRunResult runResult)
    {
        var builder = new StringBuilder();
        if (!string.IsNullOrEmpty(StatusDetails))
            builder.Append("Script Details: ").Append(StatusDetails).Append('\n');
        builder.Append(runResult.Details ?? "No additional details provided.");
        return builder.ToString();
    }

    #endregion

    #region Protected Methods

    protected void ShowStatus(string message)
    {
        StatusDetails = message;
        if (Options.LogStatusToFile)
            Logger.Debug(message);
    }

    protected void ClearStatus()
    {
        StatusDetails = string.Empty;
    }

    protected void ShowStatus(string message, params object[] args)
    {
        var msg = args.Length > 0 ? string.Format(CultureInfo.CurrentCulture, message, args) : message;
        ShowStatus(msg);
    }

    protected void Wait(int milliseconds) => Token.Wait(milliseconds);

    #endregion
}
