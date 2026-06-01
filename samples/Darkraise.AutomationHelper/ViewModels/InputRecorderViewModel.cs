using System.Collections.ObjectModel;
using System.Text;
using System.Windows;
using System.Windows.Input;
using Darkraise.AutomationHelper.Models;
using Darkraise.AutomationHelper.Services;
using Darkraise.Mvvm;

namespace Darkraise.AutomationHelper.ViewModels;

public class InputRecorderViewModel : DarkraiseScreen
{
    InputRecordingService? _recordingService;

    bool _isRecording;
    bool _isPaused;
    string _generatedCode = "";
    string _statusText = "Ready";

    public InputRecorderViewModel()
    {
        DisplayName = "Input Recorder";

        ToggleRecordingCommand = new RelayCommand(ToggleRecording);
        TogglePauseCommand = new RelayCommand(TogglePause);
        ClearActionsCommand = new RelayCommand(ClearActions);
        UndoLastActionCommand = new RelayCommand(UndoLastAction);
        CopyCodeCommand = new RelayCommand(CopyCode);
    }

    public ICommand ToggleRecordingCommand { get; }
    public ICommand TogglePauseCommand { get; }
    public ICommand ClearActionsCommand { get; }
    public ICommand UndoLastActionCommand { get; }
    public ICommand CopyCodeCommand { get; }

    // -------------------------------------------------------------------------
    // Properties
    // -------------------------------------------------------------------------

    public ObservableCollection<RecordedAction> RecordedActions { get; } = [];

    public RecordingOptions Options { get; } = new();

    public bool IsRecording
    {
        get => _isRecording;
        set
        {
            _isRecording = value;
            NotifyOfPropertyChange();
        }
    }

    public bool IsPaused
    {
        get => _isPaused;
        set
        {
            _isPaused = value;
            NotifyOfPropertyChange();
        }
    }

    public string GeneratedCode
    {
        get => _generatedCode;
        set
        {
            _generatedCode = value;
            NotifyOfPropertyChange();
        }
    }

    public string StatusText
    {
        get => _statusText;
        set
        {
            _statusText = value;
            NotifyOfPropertyChange();
        }
    }

    // -------------------------------------------------------------------------
    // Actions
    // -------------------------------------------------------------------------

    public void ToggleRecording()
    {
        if (!IsRecording)
            StartRecording();
        else
            StopRecording();
    }

    public void TogglePause()
    {
        if (_recordingService is null || !IsRecording)
            return;

        if (IsPaused)
        {
            _recordingService.Resume();
            IsPaused = false;
            StatusText = $"Recording... {RecordedActions.Count} actions";
        }
        else
        {
            _recordingService.Pause();
            IsPaused = true;
            StatusText = "Paused";
        }
    }

    public void ClearActions()
    {
        RecordedActions.Clear();
        GeneratedCode = "";
        StatusText = IsRecording ? $"Recording... 0 actions" : "Ready";
    }

    public void UndoLastAction()
    {
        if (RecordedActions.Count == 0)
            return;
        RecordedActions.RemoveAt(RecordedActions.Count - 1);
        UpdateGeneratedCode();

        if (IsRecording)
            StatusText = $"Recording... {RecordedActions.Count} actions";
    }

    public void CopyCode()
    {
        if (!string.IsNullOrEmpty(GeneratedCode))
            Clipboard.SetText(GeneratedCode);
    }

    // -------------------------------------------------------------------------
    // Recording lifecycle
    // -------------------------------------------------------------------------

    void StartRecording()
    {
        RecordedActions.Clear();
        GeneratedCode = "";

        _recordingService = new InputRecordingService();
        _recordingService.ActionRecorded += OnActionRecorded;
        _recordingService.Start(Options);

        IsRecording = true;
        IsPaused = false;
        StatusText = "Recording... 0 actions";

        MinimizeApp();
    }

    void StopRecording()
    {
        if (_recordingService is null)
            return;

        _recordingService.ActionRecorded -= OnActionRecorded;
        _recordingService.Stop();
        _recordingService.Dispose();
        _recordingService = null;

        IsRecording = false;
        IsPaused = false;

        UpdateGeneratedCode();
        StatusText = $"Ready — {RecordedActions.Count} actions recorded";

        RestoreApp();
    }

    // -------------------------------------------------------------------------
    // Event handler
    // -------------------------------------------------------------------------

    void OnActionRecorded(RecordedAction action)
    {
        Application.Current.Dispatcher.Invoke(() =>
        {
            RecordedActions.Add(action);
            StatusText = $"Recording... {RecordedActions.Count} actions";
        });
    }

    // -------------------------------------------------------------------------
    // Code generation
    // -------------------------------------------------------------------------

    void UpdateGeneratedCode()
    {
        if (RecordedActions.Count == 0)
        {
            GeneratedCode = "";
            return;
        }

        var sb = new StringBuilder();

        foreach (var action in RecordedActions)
        {
            if (action.DelayFromPrevious.TotalMilliseconds > 100)
            {
                var ms = (int)action.DelayFromPrevious.TotalMilliseconds;
                sb.AppendLine($"Thread.Sleep({ms});");
            }

            sb.AppendLine(action.GeneratedCode);
        }

        GeneratedCode = sb.ToString().TrimEnd();
    }

    // -------------------------------------------------------------------------
    // Window helpers
    // -------------------------------------------------------------------------

    static void MinimizeApp()
    {
        var mainWindow = Application.Current?.MainWindow;
        if (mainWindow is not null)
            mainWindow.WindowState = WindowState.Minimized;
    }

    static void RestoreApp()
    {
        var mainWindow = Application.Current?.MainWindow;
        if (mainWindow is null)
            return;
        mainWindow.WindowState = WindowState.Normal;
        mainWindow.Activate();
    }

    // -------------------------------------------------------------------------
    // Lifecycle
    // -------------------------------------------------------------------------

    protected override Task OnDeactivatedAsync(bool close, CancellationToken cancellationToken)
    {
        if (close && IsRecording)
            StopRecording();

        return base.OnDeactivatedAsync(close, cancellationToken);
    }
}
