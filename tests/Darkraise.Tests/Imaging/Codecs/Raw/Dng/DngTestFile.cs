using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Compression;
using Darkraise.Imaging.Formats.Raw.Dng;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tests.Codecs.Tiff;
using Darkraise.IO;

namespace Darkraise.Tests.Imaging.Codecs.Raw.Dng;

// Small DNGs written tag by tag: a sound one, and what a test changes in it.
internal static class DngTestFile
{
    public const int Width = 8;
    public const int Height = 6;

    // The D65 matrix of the corpus, in ten-thousandths.
    public static readonly int[] MatrixD65 = [6722, -635, -963, -4287, 12460, 2028, -908, 2162, 5668];
    public static readonly int[] MatrixA = [7657, -1847, -607, -4083, 11966, 2389, -604, 1418, 7383];

    // 8x6 samples of 16 bits under red, green, green, blue in one strip, everything in the first directory.
    public static byte[] Build(Action<TiffTestDirectory>? change = null)
    {
        var tiff = new TiffTestFile();
        TiffTestDirectory raw = tiff.Add(RawDirectory(tiff)).Bytes(50706, 1, [1, 4, 0, 0]);
        change?.Invoke(raw);
        return tiff.Build();
    }

    // A preview in the first directory and the raw picture in its SubIFD.
    public static byte[] BuildWithPreview(
        Action<TiffTestFile, TiffTestDirectory> changePreview,
        Action<TiffTestDirectory>? changeRaw = null
    )
    {
        var tiff = new TiffTestFile();
        TiffTestDirectory raw = RawDirectory(tiff);
        changeRaw?.Invoke(raw);
        TiffTestDirectory first = tiff.Add(tiff.Page(4, 3, 8, 3, 2)).Long(254, 1).Bytes(50706, 1, [1, 4, 0, 0]);
        first.Pointer(330, raw);
        changePreview(tiff, first);
        return tiff.Build();
    }

    public static TiffTestDirectory RawDirectory(TiffTestFile tiff) =>
        tiff.Page(Width, Height, 16, 1, 32803)
            .Long(254, 0)
            .Short(33421, 2, 2)
            .Bytes(33422, 1, [0, 1, 1, 2])
            .Rationals(50721, MatrixD65);

    public static TiffTestDirectory Set(this TiffTestDirectory directory, ushort tag, ushort type, params ulong[] values) =>
        directory.Remove(tag).Entry(tag, type, values);

    // Signed rationals over 10,000.
    public static TiffTestDirectory Rationals(this TiffTestDirectory directory, ushort tag, params int[] values) =>
        directory.Set(tag, 10, [.. values.Select(value => (uint)value | 10_000UL << 32)]);

    public static TiffTestDirectory Opcodes(this TiffTestDirectory directory, ushort tag, params (int Code, uint[] Data)[] list)
    {
        var words = new List<uint> { (uint)list.Length };
        foreach ((int code, uint[] data) in list)
            words.AddRange([(uint)code, 0x01030000, 0, (uint)data.Length * 4, .. data]);
        return directory.Remove(tag).Bytes(tag, 7, [.. words.SelectMany(word => BitConverter.GetBytes(word).Reverse())]);
    }

    // The quantization and Huffman tables of a JPEG stream as a stream of their own, and the stream without them.
    public static (byte[] Tables, byte[] Stream) SplitTables(ReadOnlySpan<byte> jpeg)
    {
        List<byte> tables = [0xFF, 0xD8];
        List<byte> stream = [0xFF, 0xD8];
        int at = 2;
        while (jpeg[at + 1] != 0xDA)
        {
            int length = 2 + (jpeg[at + 2] << 8 | jpeg[at + 3]);
            (jpeg[at + 1] is 0xDB or 0xC4 ? tables : stream).AddRange(jpeg.Slice(at, length));
            at += length;
        }

        stream.AddRange(jpeg[at..]);
        return ([.. tables, 0xFF, 0xD9], [.. stream]);
    }

    public static DngStructure Structure(byte[] file) => DngStructure.Read(ByteSource.FromMemory(file), RawCorpusCase.Context());

    public static RawSegmentLayout Layout(byte[] file) => Structure(file).ReadLayout(DecodeLimits.Default);

    public static SizeI Size(byte[] file) => new DngReader().ReadSize(ByteSource.FromMemory(file), RawCorpusCase.Context());

    public static RawCameraColor Color(byte[] file) =>
        new DngReader().ReadColor(ByteSource.FromMemory(file), RawCorpusCase.Context());

    public static IReadOnlyList<RawPreview> Previews(byte[] file) =>
        new DngReader().ReadPreviews(ByteSource.FromMemory(file), RawCorpusCase.Context());

    // What reading headers asks for in all, in bytes.
    public static long Requested(Action read)
    {
        long requested = 0;
        AllocationHook.Requested = bytes => requested += bytes;
        try
        {
            read();
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        return requested;
    }
}
