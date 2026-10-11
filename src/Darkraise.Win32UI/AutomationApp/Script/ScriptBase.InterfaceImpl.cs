using Darkraise.Win32UI.Automation;
using Darkraise.Win32UI.AutomationApp.Script;

namespace Darkraise.Win32UI.AutomationApp;

public partial class ScriptBase : IScript
{
    public event EventHandler<StopReason>? OnStopping;
    public event EventHandler<StopReason>? OnStopped;
    public event EventHandler<ScriptExitCode>? OnExited;
    public event EventHandler<ScriptStatus>? OnStatusChanged;

    private int _currentAttempt;
    private string _statusDetails = string.Empty;
    private ScriptStatus _status = ScriptStatus.Standby;

    public int CurrentAttempt
    {
        get => _currentAttempt;
        set
        {
            if (Set(ref _currentAttempt, value, nameof(CurrentAttempt)))
                _debouncer.Debounce(PopulateStatusText);
        }
    }

    public string StatusDetails
    {
        get => _statusDetails;
        set
        {
            if (Set(ref _statusDetails, value, nameof(StatusDetails)))
                _debouncer.Debounce(PopulateStatusText);
        }
    }

    public bool IsRunning => Status == ScriptStatus.Running || Status == ScriptStatus.Paused;

    public ScriptStatus Status
    {
        get => _status;
        set
        {
            if (Set(ref _status, value, nameof(Status)))
            {
                OnStatusChanged?.Invoke(this, value);
                _debouncer.Debounce(PopulateStatusText);
            }
        }
    }

    public void Start(ScriptOptions? options = null)
    {
        try
        {
            if (options != null)
                Options = options;
            Hwnd = InitializeHwnd();

            if (!IsSupported(out var currentResolution))
            {
                var supportedResolutions = string.Join("\r\n", SupportedResolutions.Select(x => x.ToString()));
                var errorMessage =
                    $"Resolution not supported!\r\nDetected resolution: {currentResolution}\r\nSupported resolution:\r\n{supportedResolutions}";
                Logger.Error(new AutomationException(errorMessage), errorMessage);
                ExitScript(ScriptExitCode.AutoOnFailed);
                return;
            }
            else
            {
                ResolutionKey = currentResolution;
            }

            if (Options.ShowControlOnly)
                return;

            StartInnerTask();
        }
        catch (Exception ex)
        {
            Logger.Error(ex);
            ExitScript(ScriptExitCode.AutoOnFailed);
        }
    }

    /// <inheritdoc />
    public void StopScript()
    {
        if (_interruptionTokenSource.IsPaused)
            ResumeScript();
        _interruptionTokenSource.Cancel();
    }

    public Task Pause()
    {
        Status = ScriptStatus.Paused;
        return _interruptionTokenSource.PauseAsync();
    }

    /// <inheritdoc />
    public void ResumeScript()
    {
        _interruptionTokenSource.Resume();
        Status = ScriptStatus.Running;
    }

    /// <inheritdoc />
    public void ExitScript(ScriptExitCode exitCode)
    {
        if (IsRunning)
            StopScript();
        _innerTask?.Wait();
        _triggers.Stop();
        _triggers.Dispose();
        Logger.Dispose();
        OnExited?.Invoke(this, exitCode);
    }

    private bool IsSupported(out string currentResolution)
    {
        currentResolution = string.Empty;
        if (Hwnd.IsNull)
            return true;

        var clientRect = Hwnd.ClientRect;
        var resKey = $"{clientRect.Width}x{clientRect.Height}";
        if (SupportedResolutions.Length > 0)
        {
            if (!SupportedResolutions.Any(res => res.Key == resKey && res.IsFullScreen == Hwnd.IsFullScreen))
            {
                Logger.Error(
                    new AutomationException($"Resolution {resKey} is not supported."),
                    $"Resolution {resKey} is not supported."
                );
                return false;
            }
            else
            {
                Logger.Info($"Resolution {resKey} is OK.");
                currentResolution = resKey;
                return true;
            }
        }

        return true;
    }
}
