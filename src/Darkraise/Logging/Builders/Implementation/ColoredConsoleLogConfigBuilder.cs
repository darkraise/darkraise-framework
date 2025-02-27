using System;
using Darkraise.Logging.Configurations;
using Darkraise.Logging.Configurations.Implementation;

namespace Darkraise.Logging.Builders.Implementation;

internal class ColoredConsoleLogConfigBuilder
    : LogConfigBuilder<IColoredConsoleLogConfig, IColoredConsoleLogConfigBuilder>,
        IColoredConsoleLogConfigBuilder
{
    public void ConfigureColors(Action<ILeveledConsoleColorBuilder> config)
    {
        var builder = new LeveledConsoleColorBuilder(Config);
        config?.Invoke(builder);
    }

    protected override IColoredConsoleLogConfig CreateLogConfigInstance()
    {
        return new ColoredConsoleLogConfig();
    }
}

internal class LeveledConsoleColorBuilder(IColoredConsoleLogConfig logConfig) : ILeveledConsoleColorBuilder
{
    protected IColoredConsoleLogConfig _config = logConfig;

    public IConsoleColorBuilder Level(LogLevel logLevel)
    {
        return new ConsoleColorBuilder(logLevel, _config);
    }
}

internal class ConsoleColorBuilder(LogLevel logLevel, IColoredConsoleLogConfig logConfig)
    : LeveledConsoleColorBuilder(logConfig),
        IConsoleColorBuilder
{
    private readonly LogLevel _forLevel = logLevel;

    public ILeveledConsoleColorBuilder HasBackground(ConsoleColor consoleColor)
    {
        if (_config.BackgroundColors.ContainsKey(_forLevel))
        {
            _config.BackgroundColors[_forLevel] = consoleColor;
        }
        else
        {
            _config.BackgroundColors.Add(_forLevel, consoleColor);
        }

        return this;
    }

    public ILeveledConsoleColorBuilder HasForeground(ConsoleColor consoleColor)
    {
        if (_config.ForegroundColors.ContainsKey(_forLevel))
        {
            _config.ForegroundColors[_forLevel] = consoleColor;
        }
        else
        {
            _config.ForegroundColors.Add(_forLevel, consoleColor);
        }

        return this;
    }
}
