using System;
using System.Text;

namespace Darkraise.Logging;

public sealed class LogInfo(LogSource source, string method, int line, LogLevel logLevel = LogLevel.Info)
{
    public LogLevel LogLevel { get; } = logLevel;

    internal int Line { get; } = line;

    internal string Method { get; } = method;

    internal LogSource Source { get; } = source;

    internal DateTimeOffset Timestamp { get; } = DateTimeOffset.Now;

    public override string ToString()
    {
        return ToString(LogSettings.DefaultConfiguration);
    }

    internal string ToString(ILogConfig loggerConfiguration)
    {
        var stringBuilder = new StringBuilder(
            Timestamp.ToString(loggerConfiguration?.DateTimeFormat ?? "yyyy-MM-dd HH:mm:ss.fff")
        );
         stringBuilder
            .Append(" [")
            .Append($"{LogLevel, -5}".ToUpper())
            .Append("] ")
            .Append(loggerConfiguration!.UseShortSource ? Source.ShortSource : Source.Source)
            .Append(':')
            .Append(Method)
            .Append('(')
            .Append(Line)
            .Append(')');
        return stringBuilder.ToString();
    }
}
