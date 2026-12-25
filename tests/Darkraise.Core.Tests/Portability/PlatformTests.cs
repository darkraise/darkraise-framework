namespace Darkraise.Tests.Portability;

public sealed class PlatformTests(ITestOutputHelper output)
{
    [Fact]
    public void Platform_reports_what_it_offers() => PlatformReport.WriteTo(output);
}
