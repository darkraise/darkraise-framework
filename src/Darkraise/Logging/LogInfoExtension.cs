using System;

namespace Darkraise.Logging;

public static class LogInfoExtension
{
    public static void Write(this LogInfo logInfo, string messageTemplate, params object[] logParameters)
    {
        if (logInfo is null)
        {
            return;
        }

        foreach (var logWriter in LogSettings.GetLogWriters(logInfo.LogLevel))
        {
            logWriter.Write(logInfo, messageTemplate, logParameters);
        }
    }

    public static void WriteLine(this LogInfo logInfo, string messageTemplate, params object[] logParameters)
    {
        if (logInfo is null)
        {
            return;
        }

        foreach (var logWriter in LogSettings.GetLogWriters(logInfo.LogLevel))
        {
            logWriter.WriteLine(logInfo, messageTemplate, logParameters);
        }
    }

    public static void WriteLine(
        this LogInfo logInfo,
        Exception exception,
        string? messageTemplate = null,
        params object[] logParameters
    )
    {
        if (logInfo is null)
        {
            return;
        }

        foreach (var logWriter in LogSettings.GetLogWriters(logInfo.LogLevel))
        {
            logWriter.WriteLine(logInfo, exception, messageTemplate, logParameters);
        }
    }
}
