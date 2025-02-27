namespace Darkraise.Logging.Builders.Implementation;

internal abstract class LogConfigBuilder<TLogConfig, TLogConfigBuilder>
    : ILogConfigBuilder<TLogConfig, TLogConfigBuilder>,
        ILogConfigBuilderAction<TLogConfig>
    where TLogConfig : ILogConfig
    where TLogConfigBuilder : ILogConfigBuilder<TLogConfig, TLogConfigBuilder>
{
    public LogConfigBuilder()
    {
        Config = CreateLogConfigInstance();
    }

    protected readonly TLogConfig Config;
    protected abstract TLogConfig CreateLogConfigInstance();

    public ILogConfigBuilder<TLogConfig, TLogConfigBuilder> LogOneLevelOnly(bool onlyForThisLevel)
    {
        Config.ForOneLogLevelOnly = onlyForThisLevel;
        return this;
    }

    public ILogConfigBuilder<TLogConfig, TLogConfigBuilder> UseShortSource(bool useShortSource)
    {
        Config.UseShortSource = useShortSource;
        return this;
    }

    public ILogConfigBuilder<TLogConfig, TLogConfigBuilder> WithLineFormat(string format)
    {
        Config.LogLineFormat = format;
        return this;
    }

    public ILogConfigBuilder<TLogConfig, TLogConfigBuilder> WithDateTimeFormat(string format)
    {
        Config.DateTimeFormat = format;
        return this;
    }

    public ILogConfigBuilder<TLogConfig, TLogConfigBuilder> IgnoreLevels(params LogLevel[] levels)
    {
        Config.ExcludeLevels.AddRange(levels);
        return this;
    }

    public TLogConfig Build()
    {
        return Config;
    }
}
