namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Controls;

public class ApplicationConfigurationTests
{
    [Fact]
    public void Defaults_AreProductionSafe()
    {
        var config = new ApplicationConfiguration();

        Assert.Equal(1200, config.WindowWidth);
        Assert.Equal(800, config.WindowHeight);
        Assert.False(config.SingleInstance);
        Assert.Equal(ShutdownMode.OnLastWindowClose, config.ShutdownMode);
    }
}
