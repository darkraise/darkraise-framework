using Darkraise.Logging.Configurations;
using System;

namespace Darkraise.Logging.Builders;

public interface IColoredConsoleLogConfigBuilder
    : ILogConfigBuilder<IColoredConsoleLogConfig, IColoredConsoleLogConfigBuilder>
{
    void ConfigureColors(Action<ILeveledConsoleColorBuilder> config);
}

public interface ILeveledConsoleColorBuilder
{
    IConsoleColorBuilder Level(LogLevel logLevel);
}

public interface IConsoleColorBuilder : ILeveledConsoleColorBuilder
{
    ILeveledConsoleColorBuilder HasBackground(ConsoleColor consoleColor);
    ILeveledConsoleColorBuilder HasForeground(ConsoleColor consoleColor);
}
