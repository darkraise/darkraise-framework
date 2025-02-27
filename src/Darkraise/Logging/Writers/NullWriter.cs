namespace Darkraise.Logging.Writers;

internal class NullWriter(LogLevel logLevels = LogLevel.None) : LogWriterBase<ILogConfig>(logLevels)
{
    protected override void WriteLog(LogInfo logInfo, string messageTemplate, params object[] logParameters)
    {
        return;
    }
}
