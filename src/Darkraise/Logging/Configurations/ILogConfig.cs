using System.Collections.Generic;
using System.ComponentModel;

namespace Darkraise.Logging;

public interface ILogConfig
{
    [DefaultValue(false)]
    bool UseShortSource { get; set; }

    [DefaultValue("yyyy-MM-dd HH:mm:ss.fff")]
    string DateTimeFormat { get; set; }

    [DefaultValue("{0} - {1}")]
    string LogLineFormat { get; set; }

    [DefaultValue(false)]
    bool ForOneLogLevelOnly { get; set; }

    List<LogLevel> ExcludeLevels { get; set; }
}
