using Darkraise.AotTests.Modules;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Xunit;

namespace Darkraise.Tests.Imaging.Codecs.Jpeg;

// There is no managed QM encoder to build streams with, so these tests read a corpus file the AOT checks embed; the
// ConformanceTests rows of the arithmetic cases cover the statistics reset at each restart and the DAC conditioning.
public sealed class ArithmeticDecodeTests
{
    [Fact]
    public void Cancels_per_mcu_row()
    {
        byte[] file = Convert.FromBase64String(CodecChecks.ArithmeticJpeg);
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
