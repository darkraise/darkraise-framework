using System.Globalization;
using Darkraise.Logging;

namespace Darkraise.Win32UI.AutomationApp.Logging;

public class ScriptFileSink : ILogSink
{
    private readonly SimpleFileSink _debugSink;
    private readonly SimpleFileSink _errorSink;

    public string Name { get; }
    public LogLevel MinimumLevel => LogLevel.Trace;

    public ScriptFileSink(string scriptName, ScriptFileSinkOptions? options = null)
    {
        options ??= new ScriptFileSinkOptions();
        Name = $"ScriptFile:{scriptName}";

        var timestamp = DateTime.Now;
        var sanitizedName = SanitizeFileName(scriptName);

        var variables = new Dictionary<string, string>
        {
            ["AppDirectory"] = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/'),
            ["ScriptName"] = sanitizedName,
        };

        var directory = ExpandVariables(options.DirectoryPath, variables);
        Directory.CreateDirectory(directory);

        var debugFilename = options.DebugFilenamePattern.Replace(
            "{Timestamp:yyyy_MM_dd_HHmmss}",
            timestamp.ToString("yyyy_MM_dd_HHmmss", CultureInfo.InvariantCulture)
        );
        var errorFilename = options.ErrorFilenamePattern.Replace(
            "{Timestamp:yyyy_MM_dd_HHmmss}",
            timestamp.ToString("yyyy_MM_dd_HHmmss", CultureInfo.InvariantCulture)
        );

        _debugSink = new SimpleFileSink(
            Path.Combine(directory, debugFilename),
            minimumLevel: LogLevel.Trace,
            fileSizeLimitBytes: options.FileSizeLimitBytes,
            retainedFileCountLimit: options.RetainedFileCountLimit
        );

        _errorSink = new SimpleFileSink(
            Path.Combine(directory, errorFilename),
            minimumLevel: LogLevel.Error,
            fileSizeLimitBytes: options.FileSizeLimitBytes,
            retainedFileCountLimit: options.RetainedFileCountLimit
        );
    }

    public void Emit(LogEvent logEvent)
    {
        if (logEvent.Level >= LogLevel.Error)
            _errorSink.Emit(logEvent);
        else
            _debugSink.Emit(logEvent);
    }

    public ValueTask EmitAsync(LogEvent logEvent, CancellationToken cancellationToken = default)
    {
        Emit(logEvent);
        return ValueTask.CompletedTask;
    }

    public void Flush()
    {
        _debugSink.Flush();
        _errorSink.Flush();
    }

    public ValueTask FlushAsync(CancellationToken cancellationToken = default)
    {
        Flush();
        return ValueTask.CompletedTask;
    }

    public void Dispose()
    {
        _debugSink.Dispose();
        _errorSink.Dispose();
        GC.SuppressFinalize(this);
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return string.Concat(name.Select(c => Array.IndexOf(invalid, c) >= 0 ? '_' : c));
    }

    private static string ExpandVariables(string template, Dictionary<string, string> variables)
    {
        var result = template;
        foreach (var (key, value) in variables)
            result = result.Replace($"{{{key}}}", value);
        return Environment.ExpandEnvironmentVariables(result);
    }
}
