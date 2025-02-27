using System;
using Darkraise.Logging.Configurations;

namespace Darkraise.Logging.Writers;

internal class ColoredConsoleLogWriter(LogLevel logLevels) : LogWriterBase<IColoredConsoleLogConfig>(logLevels)
{
    private readonly object _lock = new();

    protected override void WriteLog(LogInfo logInfo, string messageTemplate, params object[] logParameters)
    {
        if (!Configuration.BackgroundColors.TryGetValue(logInfo.LogLevel, out var backgroundColor))
        {
            backgroundColor = ConsoleColor.Black;
        }

        if (!Configuration.ForegroundColors.TryGetValue(logInfo.LogLevel, out var foregroundColor))
        {
            foregroundColor = ConsoleColor.White;
        }
        // Make sure the colors don't mix, as the write is not atomic.
        lock (_lock)
        {
            Console.BackgroundColor = backgroundColor;
            Console.ForegroundColor = foregroundColor;
            Console.Write(Format(logInfo, messageTemplate, logParameters));
            Console.ResetColor();
        }
    }
}
