using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Windows.Input;
using Darkraise.Automation;
using Darkraise.Automation.FileSystem;
using Darkraise.WpfEx;
using Timer = Darkraise.Automation.Timer;

namespace Darkraise.WpfDemo.ViewModels;

public class FileToolsDemoViewModel : DarkraiseScreen
{
    // --- PathName ---
    private string _pathInput = @"%USERPROFILE%\Documents\example.txt";
    private string _pathOutput = "";

    // --- File Operations ---
    private string _fileOpsPath = "";
    private string _fileOpsOutput = "";

    // --- FileWatcher ---
    private string _watchDirectory = "";
    private string _watchFilter = "*.*";
    private bool _isWatching;

    // --- Timer ---
    private int _timerInterval = 1000;
    private int _timerFireCount;
    private bool _isTimerRunning;
    private string _timerStatus = "";
    private string _timerMode = "Every";

    private FileWatcher? _fileWatcher;
    private Timer? _currentTimer;
    private string? _tempDirectory;

    public FileToolsDemoViewModel()
    {
        DisplayName = "File Tools";
    }

    // ========== PathName Utilities ==========

    public string PathInput
    {
        get => _pathInput;
        set => Set(ref _pathInput, value);
    }

    public string PathOutput
    {
        get => _pathOutput;
        set => Set(ref _pathOutput, value);
    }

    public ICommand PathExpandCommand => new RelayCommand(() => RunPathOp("Expand", () => PathName.Expand(PathInput)));
    public ICommand PathNormalizeCommand => new RelayCommand(() => RunPathOp("Normalize", () => PathName.Normalize(PathInput)));
    public ICommand PathIsFullCommand => new RelayCommand(() => RunPathOp("IsFullPath", () => PathName.IsFullPath(PathInput).ToString()));
    public ICommand PathGetDirCommand => new RelayCommand(() => RunPathOp("GetDirectory", () => PathName.GetDirectory(PathInput) ?? "(null)"));
    public ICommand PathGetFileNameCommand => new RelayCommand(() => RunPathOp("GetFileName", () => PathName.GetFileName(PathInput)));
    public ICommand PathGetNameNoExtCommand => new RelayCommand(() => RunPathOp("GetFileNameWithoutExtension", () => PathName.GetFileNameWithoutExtension(PathInput)));
    public ICommand PathGetExtCommand => new RelayCommand(() => RunPathOp("GetExtension", () => PathName.GetExtension(PathInput)));
    public ICommand PathGetTempCommand => new RelayCommand(() => RunPathOp("GetTempPath", PathName.GetTempPath));
    public ICommand PathSpecialFoldersCommand => new RelayCommand(ShowSpecialFolders);

    private void RunPathOp(string name, Func<string> op)
    {
        try
        {
            PathOutput = $"{name}:\n{op()}";
        }
        catch (Exception ex)
        {
            PathOutput = $"{name} Error:\n{ex.Message}";
        }
    }

    private void ShowSpecialFolders()
    {
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine("Special Folders:");
            sb.AppendLine($"  Temp:         {SpecialFolders.Temp}");
            sb.AppendLine($"  Desktop:      {SpecialFolders.Desktop}");
            sb.AppendLine($"  Documents:    {SpecialFolders.Documents}");
            sb.AppendLine($"  AppData:      {SpecialFolders.AppData}");
            sb.AppendLine($"  LocalAppData: {SpecialFolders.LocalAppData}");
            sb.AppendLine($"  UserProfile:  {SpecialFolders.UserProfile}");
            sb.AppendLine($"  Downloads:    {SpecialFolders.Downloads}");
            sb.AppendLine($"  ProgramFiles: {SpecialFolders.ProgramFiles}");
            PathOutput = sb.ToString();
        }
        catch (Exception ex)
        {
            PathOutput = $"Error: {ex.Message}";
        }
    }

    // ========== File Operations ==========

    public string FileOpsPath
    {
        get => _fileOpsPath;
        set => Set(ref _fileOpsPath, value);
    }

    public string FileOpsOutput
    {
        get => _fileOpsOutput;
        set => Set(ref _fileOpsOutput, value);
    }

    public ICommand CreateTempFileCommand => new RelayCommand(DoCreateTempFile);
    public ICommand LoadFileTextCommand => new RelayCommand(DoLoadFileText);
    public ICommand FileInfoCommand => new RelayCommand(DoFileInfo);
    public ICommand FormatSizeCommand => new RelayCommand(DoFormatSize);

    private void DoCreateTempFile()
    {
        try
        {
            var path = PathName.GetTempFileName();
            FileSystemHelper.SaveText(path, $"Darkraise demo file created at {DateTime.Now:O}");
            FileOpsPath = path;
            FileOpsOutput = $"Created temp file:\n{path}";
        }
        catch (Exception ex)
        {
            FileOpsOutput = $"Error: {ex.Message}";
        }
    }

    private void DoLoadFileText()
    {
        if (string.IsNullOrWhiteSpace(FileOpsPath))
        {
            FileOpsOutput = "Enter a file path or create a temp file first.";
            return;
        }

        try
        {
            if (!FileSystemHelper.Exists(FileOpsPath))
            {
                FileOpsOutput = "File does not exist.";
                return;
            }

            var text = FileSystemHelper.LoadText(FileOpsPath);
            FileOpsOutput = $"Content ({text.Length} chars):\n{text}";
        }
        catch (Exception ex)
        {
            FileOpsOutput = $"Error: {ex.Message}";
        }
    }

    private void DoFileInfo()
    {
        if (string.IsNullOrWhiteSpace(FileOpsPath))
        {
            FileOpsOutput = "Enter a file path first.";
            return;
        }

        try
        {
            if (!FileSystemHelper.Exists(FileOpsPath))
            {
                FileOpsOutput = "File/directory does not exist.";
                return;
            }

            var size = FileSystemHelper.GetSize(FileOpsPath);
            var attrs = FileSystemHelper.GetAttributes(FileOpsPath);
            var lastWrite = FileSystemHelper.GetLastWriteTime(FileOpsPath);

            var sb = new StringBuilder();
            sb.AppendLine($"Path:        {FileOpsPath}");
            sb.AppendLine($"Size:        {FileSystemHelper.FormatFileSize(size)} ({size:N0} bytes)");
            sb.AppendLine($"Attributes:  {attrs}");
            sb.AppendLine($"Last Write:  {lastWrite:yyyy-MM-dd HH:mm:ss}");
            FileOpsOutput = sb.ToString();
        }
        catch (Exception ex)
        {
            FileOpsOutput = $"Error: {ex.Message}";
        }
    }

    private void DoFormatSize()
    {
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine("FormatFileSize examples:");
            sb.AppendLine($"  0 bytes:           {FileSystemHelper.FormatFileSize(0)}");
            sb.AppendLine($"  512 bytes:         {FileSystemHelper.FormatFileSize(512)}");
            sb.AppendLine($"  1,024 bytes:       {FileSystemHelper.FormatFileSize(1024)}");
            sb.AppendLine($"  1,536 bytes:       {FileSystemHelper.FormatFileSize(1536)}");
            sb.AppendLine($"  1,048,576 bytes:   {FileSystemHelper.FormatFileSize(1_048_576)}");
            sb.AppendLine($"  1,073,741,824:     {FileSystemHelper.FormatFileSize(1_073_741_824)}");
            sb.AppendLine($"  1,099,511,627,776: {FileSystemHelper.FormatFileSize(1_099_511_627_776)}");
            FileOpsOutput = sb.ToString();
        }
        catch (Exception ex)
        {
            FileOpsOutput = $"Error: {ex.Message}";
        }
    }

    // ========== FileWatcher ==========

    public string WatchDirectory
    {
        get => _watchDirectory;
        set => Set(ref _watchDirectory, value);
    }

    public string WatchFilter
    {
        get => _watchFilter;
        set => Set(ref _watchFilter, value);
    }

    public bool IsWatching
    {
        get => _isWatching;
        set => Set(ref _isWatching, value);
    }

    public ObservableCollection<string> WatcherLog { get; } = [];

    public ICommand StartWatchingCommand => new RelayCommand(() => !IsWatching, DoStartWatching);
    public ICommand StopWatchingCommand => new RelayCommand(() => IsWatching, DoStopWatching);
    public ICommand PauseWatchingCommand => new RelayCommand(() => IsWatching && _fileWatcher is { IsPaused: false }, DoPauseWatching);
    public ICommand ResumeWatchingCommand => new RelayCommand(() => IsWatching && _fileWatcher is { IsPaused: true }, DoResumeWatching);
    public ICommand CreateTestFileCommand => new RelayCommand(DoCreateTestFile);
    public ICommand ClearWatcherLogCommand => new RelayCommand(() => WatcherLog.Clear());

    private void DoStartWatching()
    {
        try
        {
            var dir = WatchDirectory;
            if (string.IsNullOrWhiteSpace(dir))
            {
                _tempDirectory = Path.Combine(Path.GetTempPath(), "DarkraiseDemo_" + Guid.NewGuid().ToString("N")[..8]);
                Directory.CreateDirectory(_tempDirectory);
                dir = _tempDirectory;
                WatchDirectory = dir;
            }

            if (!Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            _fileWatcher = FileWatcher.Watch(dir, WatchFilter, args =>
            {
                System.Windows.Application.Current.Dispatcher.Invoke(() =>
                {
                    WatcherLog.Insert(0, $"[{DateTime.Now:HH:mm:ss}] {args.ChangeType}: {args.Name}");
                });
            });

            IsWatching = true;
            WatcherLog.Insert(0, $"[{DateTime.Now:HH:mm:ss}] Started watching: {dir} (filter: {WatchFilter})");
        }
        catch (Exception ex)
        {
            WatcherLog.Insert(0, $"[{DateTime.Now:HH:mm:ss}] Error: {ex.Message}");
        }
    }

    private void DoStopWatching()
    {
        _fileWatcher?.Dispose();
        _fileWatcher = null;
        IsWatching = false;
        WatcherLog.Insert(0, $"[{DateTime.Now:HH:mm:ss}] Watching stopped.");
    }

    private void DoPauseWatching()
    {
        _fileWatcher?.Pause();
        WatcherLog.Insert(0, $"[{DateTime.Now:HH:mm:ss}] Watching paused.");
    }

    private void DoResumeWatching()
    {
        _fileWatcher?.Resume();
        WatcherLog.Insert(0, $"[{DateTime.Now:HH:mm:ss}] Watching resumed.");
    }

    private void DoCreateTestFile()
    {
        var dir = WatchDirectory;
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
        {
            WatcherLog.Insert(0, $"[{DateTime.Now:HH:mm:ss}] Start watching a directory first.");
            return;
        }

        try
        {
            var fileName = $"test_{DateTime.Now:HHmmss_fff}.txt";
            var path = Path.Combine(dir, fileName);
            File.WriteAllText(path, $"Test file created at {DateTime.Now:O}");
            WatcherLog.Insert(0, $"[{DateTime.Now:HH:mm:ss}] Created: {fileName}");
        }
        catch (Exception ex)
        {
            WatcherLog.Insert(0, $"[{DateTime.Now:HH:mm:ss}] Error creating file: {ex.Message}");
        }
    }

    // ========== Timer ==========

    public int TimerInterval
    {
        get => _timerInterval;
        set => Set(ref _timerInterval, value);
    }

    public int TimerFireCount
    {
        get => _timerFireCount;
        set => Set(ref _timerFireCount, value);
    }

    public bool IsTimerRunning
    {
        get => _isTimerRunning;
        set => Set(ref _isTimerRunning, value);
    }

    public string TimerStatus
    {
        get => _timerStatus;
        set => Set(ref _timerStatus, value);
    }

    public string TimerMode
    {
        get => _timerMode;
        set => Set(ref _timerMode, value);
    }

    public string[] TimerModes { get; } = ["Every", "After"];

    public ICommand StartTimerCommand => new RelayCommand(() => !IsTimerRunning, DoStartTimer);
    public ICommand StopTimerCommand => new RelayCommand(() => IsTimerRunning, DoStopTimer);
    public ICommand RestartTimerCommand => new RelayCommand(() => IsTimerRunning, DoRestartTimer);
    public ICommand FireNowCommand => new RelayCommand(() => IsTimerRunning, DoFireNow);

    private void DoStartTimer()
    {
        TimerFireCount = 0;

        try
        {
            Action callback = () =>
            {
                System.Windows.Application.Current.Dispatcher.Invoke(() =>
                {
                    TimerFireCount++;
                    TimerStatus = $"[{DateTime.Now:HH:mm:ss.fff}] Fire #{TimerFireCount}";

                    if (TimerMode == "After")
                    {
                        IsTimerRunning = false;
                    }
                });
            };

            _currentTimer = TimerMode == "After"
                ? Timer.After(TimerInterval, callback)
                : Timer.Every(TimerInterval, callback);

            IsTimerRunning = true;
            TimerStatus = $"Timer started ({TimerMode}, {TimerInterval}ms)";
        }
        catch (Exception ex)
        {
            TimerStatus = $"Error: {ex.Message}";
        }
    }

    private void DoStopTimer()
    {
        _currentTimer?.Stop();
        _currentTimer?.Dispose();
        _currentTimer = null;
        IsTimerRunning = false;
        TimerStatus = $"Timer stopped. Fired {TimerFireCount} time(s).";
    }

    private void DoRestartTimer()
    {
        try
        {
            _currentTimer?.Restart(TimerInterval);
            TimerFireCount = 0;
            TimerStatus = $"Timer restarted ({TimerInterval}ms)";
        }
        catch (Exception ex)
        {
            TimerStatus = $"Error: {ex.Message}";
        }
    }

    private void DoFireNow()
    {
        try
        {
            _currentTimer?.Now();
        }
        catch (Exception ex)
        {
            TimerStatus = $"Error: {ex.Message}";
        }
    }

    // ========== Lifecycle ==========

    protected override async Task OnDeactivateAsync(bool close, CancellationToken cancellationToken)
    {
        if (close)
        {
            _fileWatcher?.Dispose();
            _fileWatcher = null;

            _currentTimer?.Stop();
            _currentTimer?.Dispose();
            _currentTimer = null;

            // Cleanup temp directory if we created one
            if (_tempDirectory != null && Directory.Exists(_tempDirectory))
            {
                try { Directory.Delete(_tempDirectory, recursive: true); } catch { /* ignore */ }
            }
        }

        await base.OnDeactivateAsync(close, cancellationToken);
    }
}
