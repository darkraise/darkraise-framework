using System;
using System.Runtime.CompilerServices;

namespace Darkraise.Logging;

public class Logger
{
    internal LogSource Source { get; }

    internal Logger(Type callerType)
    {
        ArgumentNullException.ThrowIfNull(callerType);
        Source = new LogSource(callerType);
    }

    public Logger([CallerFilePath] string? sourceFilePath = null)
    {
        Source = new LogSource(sourceFilePath);
    }

    public LogInfo? Log([CallerLineNumber] int lineNumber = 0, [CallerMemberName] string methodName = "")
    {
        return CreateLogInfo(methodName, lineNumber, LogLevel.All);
    }

    public LogInfo? Debug([CallerLineNumber] int lineNumber = 0, [CallerMemberName] string methodName = "")
    {
        return CreateLogInfo(methodName, lineNumber, LogLevel.Debug);
    }

    public LogInfo? Info([CallerLineNumber] int lineNumber = 0, [CallerMemberName] string methodName = "")
    {
        return CreateLogInfo(methodName, lineNumber, LogLevel.Info);
    }

    public LogInfo? Warn([CallerLineNumber] int lineNumber = 0, [CallerMemberName] string methodName = "")
    {
        return CreateLogInfo(methodName, lineNumber, LogLevel.Warn);
    }

    public LogInfo? Error([CallerLineNumber] int lineNumber = 0, [CallerMemberName] string methodName = "")
    {
        return CreateLogInfo(methodName, lineNumber, LogLevel.Error);
    }

    public LogInfo? Fatal([CallerLineNumber] int lineNumber = 0, [CallerMemberName] string methodName = "")
    {
        return CreateLogInfo(methodName, lineNumber, LogLevel.Fatal);
    }

    public void Log(string message, [CallerLineNumber] int lineNumber = 0, [CallerMemberName] string methodName = "")
    {
        CreateLogInfo(methodName, lineNumber, LogLevel.All)?.WriteLine(message);
    }

    public void Debug(string message, [CallerLineNumber] int lineNumber = 0, [CallerMemberName] string methodName = "")
    {
        CreateLogInfo(methodName, lineNumber, LogLevel.Debug)?.WriteLine(message);
    }

    public void Info(string message, [CallerLineNumber] int lineNumber = 0, [CallerMemberName] string methodName = "")
    {
        CreateLogInfo(methodName, lineNumber, LogLevel.Info)?.WriteLine(message);
    }

    public void Warn(string message, [CallerLineNumber] int lineNumber = 0, [CallerMemberName] string methodName = "")
    {
        CreateLogInfo(methodName, lineNumber, LogLevel.Warn)?.WriteLine(message);
    }

    public void Error(
        Exception ex,
        string? message = null,
        [CallerLineNumber] int lineNumber = 0,
        [CallerMemberName] string methodName = ""
    )
    {
        CreateLogInfo(methodName, lineNumber, LogLevel.Error)?.WriteLine(ex, message);
    }

    public void Error(string message, [CallerLineNumber] int lineNumber = 0, [CallerMemberName] string methodName = "")
    {
        CreateLogInfo(methodName, lineNumber, LogLevel.Error)?.WriteLine(message);
    }

    public void Fatal(
        string message,
        Exception? ex = null,
        [CallerLineNumber] int lineNumber = 0,
        [CallerMemberName] string methodName = ""
    )
    {
        var info = CreateLogInfo(methodName, lineNumber, LogLevel.Fatal);
        if (info == null)
        {
            return;
        }
        if (ex == null)
        {
            info.WriteLine(message);
        }
        else
        {
            info.WriteLine(ex, message);
        }
    }

    private LogInfo? CreateLogInfo(string method, int line, LogLevel logLevel = LogLevel.Info)
    {
        return Source == null ? null : new LogInfo(Source, method, line, logLevel);
    }
}

public sealed class Logger<T> : Logger
{
    public Logger()
        : base(typeof(T)) { }
}
