using System;

namespace Darkraise.Logging;

public interface ILogWriter<TConfig> : ILogWriter
    where TConfig : ILogConfig
{
    void Configure(TConfig config);
}

public interface ILogWriter
{
    LogLevel Level { get; }

    void Write(LogInfo logInfo, string messageTemplate, params object[] logParameters);

    void WriteLine(LogInfo logInfo, string messageTemplate, params object[] logParameters);

    void WriteLine(LogInfo logInfo, Exception exception, string? messageTemplate = null, params object[] logParameters);

    bool IsApplicableFor(LogLevel level);
}
