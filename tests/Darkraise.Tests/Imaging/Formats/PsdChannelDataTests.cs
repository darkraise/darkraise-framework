using System.IO.Compression;
using Darkraise.Imaging;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Psd;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// Per-layer channel planes at the level the corpus cannot reach. Every corpus layer with pixels stores
// them RLE (method 1); the only ZIP anywhere in the corpus is method 3, and no corpus file carries an
// uncompressed (method 0) or plain-ZIP (method 2) layer channel at all. Those branches and the refusals
// below are therefore pinned here against hand-derived blobs rather than against a synthesized .psd. The
// file-level cases live in PsdLayeredOpenTests.
public sealed class PsdChannelDataTests
{
    private static byte[] Decode(byte[] channel, int width, int height, int depth)
    {
        var destination = new byte[width * height * (depth / 8)];
        PsdChannelData.Decode(channel, width, height, depth, destination);
        return destination;
    }

    // A channel block is its two-byte compression word followed, for methods 2 and 3, by a zlib stream
    // of the stored plane.
    private static byte[] Zip(byte method, byte[] stored)
    {
        using var ms = new MemoryStream();
        ms.WriteByte(0);
        ms.WriteByte(method);
        using (var zlib = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(stored);
        }
        return ms.ToArray();
    }

    [Fact]
    public void Raw_EightBit_IsCopiedRowMajor()
    {
        // Compression word 0, then width*height samples with no framing at all.
        byte[] channel = [0, 0, 10, 20, 30, 40, 50, 60];

        Assert.Equal<byte[]>([10, 20, 30, 40, 50, 60], Decode(channel, 3, 2, 8));
    }

    [Fact]
    public void Raw_SixteenBit_KeepsTheFilesBigEndianSampleOrder()
    {
        // The plane is handed back exactly as stored; converting to the tile's little-endian order is the
        // importer's job, so a swap here would double-swap there.
        byte[] channel = [0, 0, 0x12, 0x34, 0xAB, 0xCD];

        Assert.Equal<byte[]>([0x12, 0x34, 0xAB, 0xCD], Decode(channel, 2, 1, 16));
    }

    [Fact]
    public void Rle_ExpandsEachScanlineFromItsOwnDeclaredLength()
    {
        // Compression word 1, then one two-byte compressed length per row, then PackBits: row 0 is a
        // three-byte literal run (control 2) and row 1 a three-fold repeat (control 254 = 257-3). The two
        // rows differ in encoding as well as in content, so a decoder that read only the first row's
        // scheme cannot satisfy both.
        byte[] channel = [0, 1, 0, 4, 0, 2, 2, 10, 20, 30, 254, 99];

        Assert.Equal<byte[]>([10, 20, 30, 99, 99, 99], Decode(channel, 3, 2, 8));
    }

    [Fact]
    public void Rle_ScanlineTableThatRunsPastTheChannel_IsRejected()
    {
        // The table is the file's own claim about where each row lives; trusting a length that overruns
        // the channel is how a hostile PSD reads someone else's memory (NFR-10).
        byte[] channel = [0, 1, 0, 4, 0, 200, 2, 10, 20, 30, 254, 99];

        var ex = Assert.Throws<MalformedFileException>(() => Decode(channel, 3, 2, 8));
        Assert.Contains("scanline", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Zip_MethodTwo_IsInflatedWithoutUndoingAPrediction()
    {
        // Methods 2 and 3 carry the same zlib stream and differ only in whether a sample is stored as
        // its difference from the one on its left. The two cases share one stored plane, so together
        // they pin the dispatch rather than the inflate: un-predicting method 2 as well returns the
        // method-3 answer here instead.
        byte[] channel = Zip(2, [10, 5, 3, 100, 1, 2]);

        Assert.Equal<byte[]>([10, 5, 3, 100, 1, 2], Decode(channel, 3, 2, 8));
    }

    [Fact]
    public void Zip_MethodThree_UndoesTheHorizontalPredictionRowByRow()
    {
        // 10, 10+5, 15+3 across row 0, then row 1 restarts from its own first sample rather than
        // carrying 18 across the row boundary — which would make it 118, 119, 121.
        byte[] channel = Zip(3, [10, 5, 3, 100, 1, 2]);

        Assert.Equal<byte[]>([10, 15, 18, 100, 101, 103], Decode(channel, 3, 2, 8));
    }

    [Fact]
    public void Zip_HeaderAskingForAPresetDictionary_IsRefused()
    {
        // FDICT in the zlib header (0x78 0x20, still a valid header checksum), a dictionary id, then the
        // original deflate data: zlib stops at the header and asks for a dictionary PSD never supplies.
        byte[] zip = Zip(2, [10, 5, 3, 100, 1, 2]);
        byte[] channel = [0, 2, 0x78, 0x20, 0, 0, 0, 1, .. zip.AsSpan(4)];

        Assert.Throws<MalformedFileException>(() => Decode(channel, 3, 2, 8));
    }

    [Fact]
    public void UnknownCompressionMethod_IsRefusedRatherThanGuessed()
    {
        byte[] channel = [0, 9, 1, 2, 3, 4, 5, 6];

        var ex = Assert.Throws<UnsupportedFormatException>(() => Decode(channel, 3, 2, 8));
        Assert.Contains("9", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AChannelTooShortToHoldItsCompressionWord_IsRefused()
    {
        Assert.Throws<MalformedFileException>(() => Decode([0], 3, 2, 8));
    }
}
