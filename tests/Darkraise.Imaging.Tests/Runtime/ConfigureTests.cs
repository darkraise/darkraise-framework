using Darkraise.Imaging;
using Darkraise.Imaging.Diagnostics;
using Xunit;

namespace Darkraise.Imaging.Tests.Runtime;

[CollectionDefinition(nameof(ConfigureTests), DisableParallelization = true)]
public sealed class ConfigureTestsDefinition;

[Collection(nameof(ConfigureTests))]
public sealed class ConfigureTests
{
    [Fact]
    public void AfterConfigure_TheNameAndTheHooksAgree()
    {
        string dir = Directory.CreateTempSubdirectory("darkraise-imaging-cfg-").FullName;
        string marks = Path.Combine(dir, "marks.log");
        Environment.SetEnvironmentVariable("CFG_AGREE_MARKS", marks);
        try
        {
            ImagingProcess.Configure("cfg-agree");

            Assert.Equal("cfg-agree", ImagingProcess.ApplicationName);
            VerificationHooks.Mark("probe");
            Assert.True(File.Exists(marks), "the hooks did not follow the configured name");
        }
        finally
        {
            Environment.SetEnvironmentVariable("CFG_AGREE_MARKS", null);
            ImagingProcess.Configure(ImagingProcess.DefaultApplicationName);
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
