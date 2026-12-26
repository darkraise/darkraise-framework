using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Codecs.JpegXl.Frames;
using Darkraise.Imaging.Codecs.JpegXl.Jpeg;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl;

// A6: TryReconstructJpeg writes each recompressed file's original JPEG byte for byte (the suite's three cases and every
// jbrd-* row), returns false without a jbrd box and writes nothing when the box is damaged.
[Trait("Category", "Conformance")]
public sealed class JxlReconstructionTests
{
    public static TheoryData<string, string> Rows() => JxlConformance.Rows("jbrd");

    [Theory]
    [MemberData(nameof(Rows))]
    public void Writes_the_original_JPEG(string corpusName, string id)
    {
        var corpus = JxlCorpus.Load(corpusName);
        var row = corpus.Cases.Single(candidate => JxlCorpus.Id(candidate) == id);
        var input = corpus.Read(row, "input.jxl");
        if (input.Data is null)
            Assert.Skip(input.SkipReason!);
        byte[] expected = corpus.Read(row, "reconstructed.jpg").Data!;

        using var output = new MemoryStream();
        Assert.True(Reconstruct(input.Data, output));
        byte[] actual = output.ToArray();
        int first = FirstDifference(expected, actual);
        Assert.True(
            first < 0,
            $"{id}: the rebuilt JPEG ({actual.Length} bytes) differs from the original ({expected.Length} bytes) at byte {first}"
        );
    }

    [Fact]
    public void Returns_false_without_a_jbrd_box()
    {
        var (corpus, row) = JxlCorpus.Find("synth-preview");
        byte[] data = corpus.Read(row, "input.jxl").Data!;
        using var output = new MemoryStream();
        Assert.False(Reconstruct(data, output));
        Assert.Equal(0, output.Length);
    }

    public static TheoryData<string> Damages() => ["brotli-end", "brotli-truncated", "header", "other-image"];

    [Theory]
    [MemberData(nameof(Damages))]
    public void Writes_nothing_for_a_damaged_box(string damage)
    {
        var (corpus, row) = JxlCorpus.Find("jbrd-exif");
        byte[] data = corpus.Read(row, "input.jxl").Data!;
        var (offset, size) = Box(data, "jbrd");
        int payload = offset + 8;
        byte[] damaged = damage switch
        {
            // The Brotli stream's last byte changed.
            "brotli-end" => Changed(data, offset + size - 1),
            // The box ends a byte early: the stream is incomplete.
            "brotli-truncated" => Shortened(data, offset, size),
            // The marker list's first bits name a marker the writer refuses.
            "header" => Changed(data, payload),
            // Another image's box, whose Huffman tables lack symbols this image's coefficients need.
            "other-image" => Spliced(data, offset, size, "jbrd-grayscale"),
            _ => throw new ArgumentOutOfRangeException(nameof(damage)),
        };

        using var output = new MemoryStream();
        var failure = Assert.Throws<MalformedFileException>(() => Reconstruct(damaged, output));
        Assert.Contains("jbrd", failure.Message, StringComparison.Ordinal);
        Assert.Equal(0, output.Length);
    }

    // Every scan's blocks are charged before the first byte, so many near-empty scans over a large image cannot run
    // past the limit. At 4096x4096 with no subsampling, a scan walks 512x512 blocks of each of its components.
    [Fact]
    public void Charges_every_scan_s_blocks_before_writing()
    {
        var (corpus, row) = JxlCorpus.Find("jbrd-progressive");
        byte[] data = corpus.Read(row, "input.jxl").Data!;
        var (offset, size) = Box(data, "jbrd");
        var jpeg = JxlJpegDataReader.Decode(
            data.AsMemory(offset + 8, size - 8),
            new JxlDecodeBudget(DecodeLimits.Default),
            TestContext.Current.CancellationToken
        );
        jpeg.Width = 4096;
        jpeg.Height = 4096;
        long work = JxlJpegWriter.ScanWork(jpeg);
        Assert.True(jpeg.Scans.Length > 1);
        Assert.Equal(512L * 512 * jpeg.Scans.Sum(scan => scan.Components.Length), work);

        var tight = new JxlDecodeBudget(new DecodeLimits { MaxDecompressedBytes = work - 1 });
        var failure = Assert.Throws<ImageLimitExceededException>(() =>
            JxlJpegWriter.Write(jpeg, tight, TestContext.Current.CancellationToken)
        );
        Assert.Contains("jbrd scans", failure.Message, StringComparison.Ordinal);
    }

    private static bool Reconstruct(byte[] data, Stream output)
    {
        using IByteSource source = ByteSource.FromMemory(data);
        return new JpegXlCodec().TryReconstructJpeg(source, output, DecodeLimits.Default, TestContext.Current.CancellationToken);
    }

    private static int FirstDifference(byte[] expected, byte[] actual)
    {
        int common = Math.Min(expected.Length, actual.Length);
        for (int i = 0; i < common; i++)
        {
            if (expected[i] != actual[i])
                return i;
        }

        return expected.Length == actual.Length ? -1 : common;
    }

    // The top-level box of the type: its offset and size, header included.
    private static (int Offset, int Size) Box(byte[] data, string type)
    {
        int position = 12;
        while (position + 8 <= data.Length)
        {
            int size = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(position));
            if (System.Text.Encoding.ASCII.GetString(data, position + 4, 4) == type)
                return (position, size);
            position += size;
        }

        throw new InvalidDataException($"no {type} box");
    }

    private static byte[] Changed(byte[] data, int at)
    {
        byte[] copy = (byte[])data.Clone();
        copy[at] ^= 0xFF;
        return copy;
    }

    private static byte[] Shortened(byte[] data, int offset, int size)
    {
        byte[] copy = [.. data.AsSpan(0, offset + size - 1), .. data.AsSpan(offset + size)];
        BinaryPrimitives.WriteUInt32BigEndian(copy.AsSpan(offset), (uint)(size - 1));
        return copy;
    }

    private static byte[] Spliced(byte[] data, int offset, int size, string donor)
    {
        var (corpus, row) = JxlCorpus.Find(donor);
        byte[] other = corpus.Read(row, "input.jxl").Data!;
        var (otherOffset, otherSize) = Box(other, "jbrd");
        return [.. data.AsSpan(0, offset), .. other.AsSpan(otherOffset, otherSize), .. data.AsSpan(offset + size)];
    }
}
