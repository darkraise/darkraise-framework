namespace Darkraise.Tests.Remote.Ssh;

public sealed class PlatformTests(ITestOutputHelper output)
{
    [Fact]
    public void Platform_reports_what_the_kernels_depend_on() => PlatformReport.WriteTo(output);
}
