using Darkraise.Imaging.Benchmarks;
using Xunit;

namespace Darkraise.Imaging.Tests.Benchmarks;

public sealed class SimdSpikeTests
{
    [Fact]
    public void Run_ProducesReport_WithScalarVectorAgreement()
    {
        var report = SimdSpike.Run();
        Assert.True(report.ScalarEqualsVector, "scalar and vector kernels must agree byte-for-byte");
        Assert.True(report.ScalarMs > 0 && report.VectorMs > 0);
        // Avx2Supported/Vector256HardwareAccelerated are hardware/AOT-config dependent — not asserted here;
        // the spike's job is to REPORT them from inside the published binary (see recorded-outcome procedure).
    }
}
