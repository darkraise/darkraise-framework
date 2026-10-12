using Darkraise.Logging;

namespace Darkraise.Win32UI.AutomationApp.Logging;

public class ScriptLogger : IDisposable
{
    private readonly ISimpleLogger _logger;
    private readonly ScriptFileSink? _fileSink;
    private readonly string _scriptName;

    public ScriptLogger(string scriptName, ISimpleLogger? logger = null)
    {
        _scriptName = scriptName;
        _fileSink = new ScriptFileSink(scriptName);

        if (logger is SimpleLogger simpleLogger)
        {
            simpleLogger.AddSink(_fileSink);
            _logger = simpleLogger;
        }
        else
        {
            _logger = new SimpleLogger(scriptName).AddSink(_fileSink);
        }
    }

    private ScriptLogger(ISimpleLogger logger, string scriptName)
    {
        _scriptName = scriptName;
        _logger = logger;
    }

    // Writes nothing and opens no file: what a script logs after its teardown has released the real logger.
    internal static ScriptLogger CreateSilent(string scriptName) => new(new SimpleLogger(scriptName), scriptName);

    public void Debug(string message) => _logger.Debug($"[{_scriptName}] {message}");

    public void Info(string message) => _logger.Information($"[{_scriptName}] {message}");

    public void Warn(string message) => _logger.Warning($"[{_scriptName}] {message}");

    public void Error(Exception ex, string message = "") => _logger.Error($"[{_scriptName}] {message}", ex);

    public void Fatal(string message, Exception? ex = null)
    {
        if (ex != null)
            _logger.Critical($"[{_scriptName}] {message}", ex);
        else
            _logger.Critical($"[{_scriptName}] {message}");
    }

    public void Dispose()
    {
        _fileSink?.Dispose();
        GC.SuppressFinalize(this);
    }
}
