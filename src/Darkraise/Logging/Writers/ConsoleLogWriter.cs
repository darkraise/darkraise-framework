using System;

namespace Darkraise.Logging.Writers;

internal class ConsoleLogWriter(LogLevel logLevels) : LogWriterBase<ILogConfig>(logLevels)
{
    protected override void WriteLog(LogInfo logInfo, string messageTemplate, params object[] logParameters)
    {
        Console.Write(Format(logInfo, messageTemplate, logParameters));
    }
}
