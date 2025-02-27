namespace Darkraise.Logging.Builders;

public interface ILogConfigBuilder<TLogConfig, TLogConfigBuilder>
    where TLogConfig : ILogConfig
    where TLogConfigBuilder : ILogConfigBuilder<TLogConfig, TLogConfigBuilder>
{
    ILogConfigBuilder<TLogConfig, TLogConfigBuilder> LogOneLevelOnly(bool onlyForThisLevel);
    ILogConfigBuilder<TLogConfig, TLogConfigBuilder> UseShortSource(bool useShortSource);
    ILogConfigBuilder<TLogConfig, TLogConfigBuilder> WithLineFormat(string format);
    ILogConfigBuilder<TLogConfig, TLogConfigBuilder> WithDateTimeFormat(string format);
    ILogConfigBuilder<TLogConfig, TLogConfigBuilder> IgnoreLevels(params LogLevel[] levels);
}

internal interface ILogConfigBuilderAction<TLogConfig>
    where TLogConfig : ILogConfig
{
    TLogConfig Build();
}
