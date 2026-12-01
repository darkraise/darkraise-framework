using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Tests.Imaging.Codecs.Jpeg;

// There is no managed QM encoder to build streams with, so these tests read the commit corpus; the ConformanceTests
// rows of the arithmetic cases cover the statistics reset at each restart and the DAC conditioning.
public sealed class ArithmeticDecodeTests
{
    [Fact]
    public void Cancels_per_mcu_row()
    {
        byte[] file = Case("synthetic-arith-seq-rst1");
        JpegHeaders headers = JpegMarkerReader.ReadHeaders(new JpegInput(file), DecodeLimits.Default, false, default);
        Assert.True(headers.Frame.McuRows > 1);
        var state = new JpegDecodeState(file, headers, new ArraySink());
        using var cts = new CancellationTokenSource();
        var calls = new List<string>();
        JpegTestHooks.OnMcuRow = stage =>
        {
            calls.Add(stage);
            if (stage == "arithmetic")
                cts.Cancel();
        };
        try
        {
            Assert.Throws<OperationCanceledException>(() =>
                ArithmeticScanDecoder.DecodeScan(headers.FirstScan, state, cts.Token)
            );
        }
        finally
        {
            JpegTestHooks.OnMcuRow = null;
        }

        Assert.Equal(["arithmetic"], calls);
    }

    private static byte[] Case(string id)
    {
        byte[] file = File.ReadAllBytes(VerificationAssets.Path($"conformance/jpeg/cases/{id}.jpg"));
        Assert.SkipWhen(
            file.AsSpan().StartsWith("version https://git-lfs.github.com/spec/v1"u8),
            "the conformance/jpeg LFS objects are not fetched"
        );
        return file;
    }

    private sealed class ArraySink : IJpegCoefficientSink
    {
        private readonly Dictionary<(int, int, int), short[]> _blocks = [];

        public Span<short> Block(int component, int blockRow, int blockColumn)
        {
            if (!_blocks.TryGetValue((component, blockRow, blockColumn), out short[]? block))
                _blocks[(component, blockRow, blockColumn)] = block = new short[64];
            return block;
        }
    }
}
