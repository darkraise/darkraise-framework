using Darkraise.Imaging.Benchmarks;
using Xunit;

namespace Darkraise.Imaging.Tests.Benchmarks;

public sealed class HarnessArgumentsTests
{
    [Fact]
    public void RowIdsAndForceGate_AreRead()
    {
        Assert.True(HarnessArguments.TryParse(["blend.tile", "--force-gate", "open.png24"], out var options, out var unknown));

        Assert.Null(unknown);
        Assert.Equal(new[] { "blend.tile", "open.png24" }, options.RowFilter);
        Assert.True(options.ForceGate);
    }

    [Fact]
    public void NoArguments_RunEveryRowWithoutForcingTheGate()
    {
        Assert.True(HarnessArguments.TryParse([], out var options, out _));

        Assert.Empty(options.RowFilter!);
        Assert.False(options.ForceGate);
    }

    [Theory]
    [InlineData("--gate")]
    [InlineData("--force-gates")]
    [InlineData("--Force-Gate")]
    public void AnUnknownFlag_IsRefusedAndNamed(string flag)
    {
        Assert.False(HarnessArguments.TryParse(["blend.tile", flag], out var options, out var unknown));

        Assert.Null(options);
        Assert.Equal(flag, unknown);
    }
}
