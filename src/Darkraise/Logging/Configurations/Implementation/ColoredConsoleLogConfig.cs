using System;
using System.Collections.Generic;

namespace Darkraise.Logging.Configurations.Implementation;

internal class ColoredConsoleLogConfig : LogConfig, IColoredConsoleLogConfig
{
    public ColoredConsoleLogConfig()
    {
        ForegroundColors = new Dictionary<LogLevel, ConsoleColor>
        {
            { LogLevel.All, ConsoleColor.DarkGray },
            { LogLevel.Debug, ConsoleColor.Gray },
            { LogLevel.Info, ConsoleColor.White },
            { LogLevel.Warn, ConsoleColor.Yellow },
            { LogLevel.Error, ConsoleColor.Red },
            { LogLevel.Fatal, ConsoleColor.DarkRed }
        };
        BackgroundColors = new Dictionary<LogLevel, ConsoleColor> { { LogLevel.Fatal, ConsoleColor.White } };
    }

    public IDictionary<LogLevel, ConsoleColor> ForegroundColors { get; set; }

    public IDictionary<LogLevel, ConsoleColor> BackgroundColors { get; set; }
}
