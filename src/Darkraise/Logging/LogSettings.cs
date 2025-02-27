using Darkraise.Logging.Builders;
using Darkraise.Logging.Builders.Implementation;
using Darkraise.Logging.Configurations;
using Darkraise.Logging.Configurations.Implementation;
using Darkraise.Logging.Writers;

namespace Darkraise.Logging;

public static class LogSettings
{
    private static readonly List<Type> AllowedMultipleWriters = [];
    private static readonly List<(ILogWriter Writer, string? Key)> Writers = [];
    internal static ILogConfig DefaultConfiguration => new LogConfig();

    public static IEnumerable<ILogWriter> GetLogWriters(LogLevel level, string? key = null)
    {
        return level == LogLevel.None ? []
            : level == LogLevel.All ? Writers.Where(x => x.Key == key).Select(x => x.Writer)
            : Writers.Where(w => w.Writer.IsApplicableFor(level) && w.Key == key).Select(x => x.Writer);
    }

    public static void AllowMultipleWriter<TLogWriter>()
        where TLogWriter : ILogWriter
    {
        AllowedMultipleWriters.Add(typeof(TLogWriter));
    }

    public static void AllowMultipleFileLogWriter()
    {
        AllowMultipleWriter<FileLogWriter>();
    }

    public static void RemoveWriter(string key)
    {
        var writers = Writers.Where(w => w.Key == key).ToList();
        foreach (var writer in writers)
        {
            if (Writers.IndexOf(writer) != -1)
            {
                try
                {
                    Writers.Remove(writer);
                }
                catch (Exception)
                {
                    // ignored
                }
            }
        }
    }

    public static void RegisterLogWriter<TLogWriter, TLogConfig>(TLogWriter logWriter, TLogConfig config, string? key = null)
        where TLogWriter : ILogWriter<TLogConfig>
        where TLogConfig : ILogConfig
    {
        var writerType = typeof(TLogWriter);
        if (Writers.Any(w => w.GetType() == writerType) && !AllowedMultipleWriters.Contains(writerType))
        {
            throw new InvalidOperationException($"The writer {typeof(TLogWriter).Name} is already registered.");
        }
        //if (key != null)
        //{
        //    var existingWriter = Writers.FirstOrDefault(w => w.Key == key);
        //    if (existingWriter != default)
        //    {
        //        Writers.Remove(existingWriter);
        //    }
        //    //throw new InvalidOperationException($"The key {key} is already registered.");

        //}
        logWriter.Configure(config);
        Writers.Add((logWriter, key));
    }

    public static void RegisterLogWriter<TLogWriter, TLogConfigBuilder, TLogConfig>(
        TLogWriter logWriter,
        TLogConfigBuilder logConfigBuilder,
        Action<TLogConfigBuilder>? config = null,
        string? key = null
    )
        where TLogWriter : ILogWriter<TLogConfig>
        where TLogConfig : ILogConfig
        where TLogConfigBuilder : ILogConfigBuilder<TLogConfig, TLogConfigBuilder>
    {
        var writerType = typeof(TLogWriter);
        if (Writers.Any(w => w.GetType() == writerType) && !AllowedMultipleWriters.Contains(writerType))
        {
            throw new InvalidOperationException($"The writer {typeof(TLogWriter).Name} is already registered.");
        }
        config?.Invoke(logConfigBuilder);
        if (logConfigBuilder is ILogConfigBuilderAction<TLogConfig> action)
        {
            logWriter.Configure(action.Build());
            Writers.Add((logWriter, key));
        }
        else
        {
            throw new InvalidOperationException("Log Config Builder must implement ILogConfigBuilderAction");
        }
    }

    public static void RegisterLogWriter<TLogWriter, TLogConfigBuilder, TLogConfig>(
        TLogWriter logWriter,
        Action<TLogConfigBuilder>? config = null
    )
        where TLogWriter : ILogWriter<TLogConfig>
        where TLogConfig : ILogConfig
        where TLogConfigBuilder : ILogConfigBuilder<TLogConfig, TLogConfigBuilder>
    {
        var configBuilder =
            (TLogConfigBuilder?)Activator.CreateInstance(typeof(TLogConfigBuilder))
            ?? throw new InvalidOperationException("Log Config Builder must implement ILogConfigBuilderAction");
        RegisterLogWriter<TLogWriter, TLogConfigBuilder, TLogConfig>(logWriter, configBuilder, config);
    }

    public static void RegisterLogWriter<TLogWriter, TLogConfigBuilder, TLogConfig>(
        LogLevel forLevel,
        Action<TLogConfigBuilder> config
    )
        where TLogWriter : ILogWriter<TLogConfig>
        where TLogConfig : ILogConfig
        where TLogConfigBuilder : ILogConfigBuilder<TLogConfig, TLogConfigBuilder>
    {
        var writer =
            (TLogWriter?)Activator.CreateInstance(typeof(TLogWriter), forLevel)
            ?? throw new InvalidOperationException("Log Writer must implement ILogWriter");
        RegisterLogWriter<TLogWriter, TLogConfigBuilder, TLogConfig>(writer, config);
    }

    public static void UseConsoleLog(LogLevel logLevel, Action<IConsoleLogConfigBuilder>? config = null)
    {
        var writer = new ConsoleLogWriter(logLevel);
        var configBuilder = new ConsoleLogConfigBuilder();
        RegisterLogWriter<ConsoleLogWriter, IConsoleLogConfigBuilder, ILogConfig>(writer, configBuilder, config);
    }

    public static void UseColoredConsoleLog(LogLevel logLevel, Action<IColoredConsoleLogConfigBuilder>? config = null)
    {
        var writer = new ColoredConsoleLogWriter(logLevel);
        var configBuilder = new ColoredConsoleLogConfigBuilder();
        RegisterLogWriter<ColoredConsoleLogWriter, IColoredConsoleLogConfigBuilder, IColoredConsoleLogConfig>(
            writer,
            configBuilder,
            config
        );
    }

    public static void UseFileLog(LogLevel logLevel, Action<IFileLogConfigBuilder>? config = null)
    {
        var writer = new FileLogWriter(logLevel);
        var configBuilder = new FileLogConfigBuilder();
        RegisterLogWriter<FileLogWriter, IFileLogConfigBuilder, IFileLogConfig>(writer, configBuilder, config);
    }

    public static void UseTraceLog(LogLevel logLevel, Action<IConsoleLogConfigBuilder>? config = null)
    {
        var writer = new TraceWriter(logLevel);
        var configBuilder = new ConsoleLogConfigBuilder();
        RegisterLogWriter<TraceWriter, IConsoleLogConfigBuilder, ILogConfig>(writer, configBuilder, config);
    }
}
