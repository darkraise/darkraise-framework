using System.Collections.ObjectModel;
using System.Windows.Input;
using Darkraise.Logging;
using Darkraise.WpfEx;

namespace Darkraise.WpfDemo.ViewModels;

public class LoggingDemoViewModel : DarkraiseScreen
{
    private SimpleLogger _logger;
    private InMemorySink _memorySink;
    private string _logOutput = "";
    private string _selectedLevel = "Information";
    private string _customMessage = "Hello from Darkraise logging!";
    private bool _useJsonFormatter;
    private bool _enrichMachineName;
    private bool _enrichThreadId;

    public LoggingDemoViewModel()
    {
        DisplayName = "Logging";
        _memorySink = new InMemorySink();
        _logger = new SimpleLogger("DemoApp", _memorySink);
        _logger.MinimumLevel = LogLevel.Trace;
    }

    public string LogOutput
    {
        get => _logOutput;
        set => Set(ref _logOutput, value);
    }

    public string SelectedLevel
    {
        get => _selectedLevel;
        set => Set(ref _selectedLevel, value);
    }

    public string CustomMessage
    {
        get => _customMessage;
        set => Set(ref _customMessage, value);
    }

    public bool UseJsonFormatter
    {
        get => _useJsonFormatter;
        set
        {
            if (Set(ref _useJsonFormatter, value))
                ReconfigureSink();
        }
    }

    public bool EnrichMachineName
    {
        get => _enrichMachineName;
        set
        {
            if (Set(ref _enrichMachineName, value))
                ReconfigureEnrichers();
        }
    }

    public bool EnrichThreadId
    {
        get => _enrichThreadId;
        set
        {
            if (Set(ref _enrichThreadId, value))
                ReconfigureEnrichers();
        }
    }

    public List<string> LogLevels { get; } =
    [
        "Trace", "Debug", "Information", "Warning", "Error", "Critical"
    ];

    public ICommand LogMessageCommand => new RelayCommand(LogMessage);
    public ICommand LogAllLevelsCommand => new RelayCommand(LogAllLevels);
    public ICommand LogWithScopeCommand => new RelayCommand(LogWithScope);
    public ICommand LogWithExceptionCommand => new RelayCommand(LogWithException);
    public ICommand ClearLogCommand => new RelayCommand(ClearLog);

    private void ReconfigureSink()
    {
        _memorySink = new InMemorySink(
            UseJsonFormatter ? new SimpleJsonFormatter() : null);
        _logger = new SimpleLogger("DemoApp", _memorySink);
        _logger.MinimumLevel = LogLevel.Trace;
        ReconfigureEnrichers();
    }

    private void ReconfigureEnrichers()
    {
        _logger = new SimpleLogger("DemoApp", _memorySink);
        _logger.MinimumLevel = LogLevel.Trace;
        if (EnrichMachineName)
            _logger.AddEnricher(new MachineNameEnricher());
        if (EnrichThreadId)
            _logger.AddEnricher(new ThreadIdEnricher());
    }

    private LogLevel ParseLevel(string level) => level switch
    {
        "Trace" => LogLevel.Trace,
        "Debug" => LogLevel.Debug,
        "Information" => LogLevel.Information,
        "Warning" => LogLevel.Warning,
        "Error" => LogLevel.Error,
        "Critical" => LogLevel.Critical,
        _ => LogLevel.Information
    };

    private void LogMessage()
    {
        var level = ParseLevel(SelectedLevel);
        _logger.Log(level, CustomMessage);
        RefreshOutput();
    }

    private void LogAllLevels()
    {
        _logger.Log(LogLevel.Trace, "This is a trace message");
        _logger.Log(LogLevel.Debug, "This is a debug message");
        _logger.Log(LogLevel.Information, "This is an information message");
        _logger.Log(LogLevel.Warning, "This is a warning message");
        _logger.Log(LogLevel.Error, "This is an error message");
        _logger.Log(LogLevel.Critical, "This is a critical message");
        RefreshOutput();
    }

    private void LogWithScope()
    {
        using (LogScope.Push("RequestId", Guid.NewGuid().ToString()[..8]))
        {
            _logger.Log(LogLevel.Information, "Processing request (inside scope)");

            using (LogScope.Push("UserId", "user-42"))
            {
                _logger.Log(LogLevel.Information, "Authenticated user (nested scope)");
            }
        }

        _logger.Log(LogLevel.Information, "Outside of scope");
        RefreshOutput();
    }

    private void LogWithException()
    {
        try
        {
            throw new InvalidOperationException("Something went wrong",
                new ArgumentException("Bad argument value"));
        }
        catch (Exception ex)
        {
            _logger.Log(LogLevel.Error, "An error occurred during processing", ex);
        }

        RefreshOutput();
    }

    private void ClearLog()
    {
        _memorySink.Clear();
        LogOutput = "";
    }

    private void RefreshOutput()
    {
        LogOutput = _memorySink.GetOutput();
    }
}

internal class InMemorySink : ILogSink
{
    private readonly List<string> _entries = [];
    private readonly ILogFormatter _formatter;

    public InMemorySink(ILogFormatter? formatter = null)
    {
        _formatter = formatter ?? new SimpleTextFormatter { IncludeProperties = true };
    }

    public string Name => "InMemory";
    public LogLevel MinimumLevel => LogLevel.Trace;

    public void Emit(LogEvent logEvent)
    {
        var formatted = _formatter.Format(logEvent);
        _entries.Add(formatted);
    }

    public ValueTask EmitAsync(LogEvent logEvent, CancellationToken cancellationToken = default)
    {
        Emit(logEvent);
        return ValueTask.CompletedTask;
    }

    public void Flush() { }
    public ValueTask FlushAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

    public string GetOutput() => string.Join("\n", _entries);
    public void Clear() => _entries.Clear();

    public void Dispose() { }
}
