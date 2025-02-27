using System;

namespace Darkraise.Logging.Writers;

public abstract class LogWriterBase<TConfig>(LogLevel logLevels) : ILogWriter<TConfig>
    where TConfig : ILogConfig
{
    public virtual TConfig Configuration { get; private set; } = default!;
    public LogLevel Level { get; } = logLevels;

    protected virtual string Format(LogInfo logInfo, string messageTemplate, params object[] parameters)
    {
        ArgumentNullException.ThrowIfNull(logInfo);
        ArgumentNullException.ThrowIfNull(messageTemplate);

        // Test if there are parameters, if not there is no need to format it!
        if (parameters != null && parameters.Length > 0)
        {
            messageTemplate = string.Format(messageTemplate, parameters);
        }

        // Format the LogInfo
        var logInfoString = logInfo.ToString(Configuration);
        return string.Format(Configuration.LogLineFormat, logInfoString, messageTemplate);
    }

    protected abstract void WriteLog(LogInfo logInfo, string messageTemplate, params object[] logParameters);

    public void Write(LogInfo logInfo, string messageTemplate, params object[] logParameters)
    {
        WriteLog(logInfo, messageTemplate, logParameters);
    }

    public void WriteLine(LogInfo logInfo, string messageTemplate, params object[] logParameters)
    {
        Write(logInfo, messageTemplate + Environment.NewLine, logParameters);
    }

    public void WriteLine(
        LogInfo logInfo,
        Exception exception,
        string? messageTemplate = null,
        params object[] logParameters
    )
    {
        if (messageTemplate != null)
        {
            WriteLine(logInfo, messageTemplate, logParameters);
        }
        if (exception != null)
        {
            WriteLine(logInfo, exception.ToString());
        }
    }

    public bool IsApplicableFor(LogLevel level)
    {
        return Configuration.ForOneLogLevelOnly
            ? Level == level
            : Level <= level && !Configuration.ExcludeLevels.Contains(level);
    }

    public virtual void Configure(TConfig config)
    {
        Configuration = config;
    }
}
