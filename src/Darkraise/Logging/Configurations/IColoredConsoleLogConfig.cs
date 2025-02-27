using System;
using System.Collections.Generic;

namespace Darkraise.Logging.Configurations;

public interface IColoredConsoleLogConfig : ILogConfig
{
    IDictionary<LogLevel, ConsoleColor> ForegroundColors { get; set; }
    IDictionary<LogLevel, ConsoleColor> BackgroundColors { get; set; }
}
