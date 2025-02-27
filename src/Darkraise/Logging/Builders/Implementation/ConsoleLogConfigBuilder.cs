using Darkraise.Logging.Configurations.Implementation;

namespace Darkraise.Logging.Builders.Implementation;

internal class ConsoleLogConfigBuilder
    : LogConfigBuilder<ILogConfig, IConsoleLogConfigBuilder>,
        IConsoleLogConfigBuilder
{
    protected override ILogConfig CreateLogConfigInstance()
    {
        return new LogConfig();
    }
}
