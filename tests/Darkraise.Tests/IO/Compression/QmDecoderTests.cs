using Darkraise.IO.Compression;
using Xunit;

namespace Darkraise.Tests.IO.Compression;

public sealed class QmDecoderTests
{
    // ITU-T T.81 Annex K.4: 256 decisions coded with one context, and the coder's output with its stuffing.
    private static readonly byte[] Compressed = Convert.FromHexString(
        "655B5144F7969D517855BFFF00FC5184C7CEF93900287D46708ECBC0F6FFD900"
    );

    private static readonly byte[] Decisions = Convert.FromHexString(
        "00020051000000C00352872AAAAAAAAA82C02000FCD79EF674EAABF7697EE74C"
    );

    [Fact]
    public void Decodes_the_T81_K4_test_sequence()
    {
        var decoder = new QmDecoder(Compressed);
        byte state = 0;

        var decoded = new byte[32];
        for (int i = 0; i < 256; i++)
            decoded[i >> 3] |= (byte)(decoder.Decode(ref state) << (7 - (i & 7)));

        Assert.Equal(Decisions, decoded);
        Assert.False(decoder.Overrun);
    }

    [Fact]
    public void Truncated_or_marker_ended_input_keeps_decoding()
    {
        var truncated = new QmDecoder(Compressed.AsSpan(0, 10));
        byte state = 0;
        for (int i = 0; i < 256; i++)
            truncated.Decode(ref state);

        Assert.True(truncated.Overrun);
        Assert.Equal(-1, truncated.Marker);

        int end = Compressed.AsSpan().IndexOf([(byte)0xFF, (byte)0xD9]) + 2;
        var ended = new QmDecoder(Compressed.AsSpan(0, end));
        state = 0;
        var decoded = new byte[32];
        for (int i = 0; i < 256; i++)
            decoded[i >> 3] |= (byte)(ended.Decode(ref state) << (7 - (i & 7)));
        for (int i = 0; i < 100; i++)
            ended.Decode(ref state);

        Assert.Equal(Decisions, decoded);
        Assert.Equal(0xD9, ended.Marker);
        Assert.False(ended.Overrun);
    }
}
