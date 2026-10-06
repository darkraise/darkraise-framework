using Darkraise.Imaging;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class TestRecoveryRootInitializerTests
{
    [Fact]
    public void EnginesInThisSuiteRecoverUnderTheTempDirectory()
    {
        Assert.Equal(ImagingProcess.DefaultApplicationName, ImagingProcess.ApplicationName);

        string? root = Environment.GetEnvironmentVariable(
            TestRecoveryRootInitializer.RecoveryRootVariable
        );

        Assert.NotNull(root);
        Assert.StartsWith(Path.GetTempPath(), root, StringComparison.OrdinalIgnoreCase);
    }
}
