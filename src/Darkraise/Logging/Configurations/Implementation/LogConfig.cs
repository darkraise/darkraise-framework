using System.Collections.Generic;

namespace Darkraise.Logging.Configurations.Implementation;

public class LogConfig : ILogConfig
{
    public bool UseShortSource { get; set; } = false;
    public string DateTimeFormat { get; set; } = "yyyy-MM-dd HH:mm:ss.fff";
    public string LogLineFormat { get; set; } = "{0} - {1}";
    public bool ForOneLogLevelOnly { get; set; } = false;
    public List<LogLevel> ExcludeLevels { get; set; } = [];
}
