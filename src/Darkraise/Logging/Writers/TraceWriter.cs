using System.Diagnostics;

namespace Darkraise.Logging.Writers;

public class TraceWriter(LogLevel logLevels) : LogWriterBase<ILogConfig>(logLevels)
{
    protected override void WriteLog(LogInfo logInfo, string messageTemplate, params object[] logParameters)
    {
        Trace.WriteLine(Format(logInfo, messageTemplate, logParameters));
    }
}
