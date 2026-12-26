using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.MediumFormat;
using Darkraise.Imaging.Tests.Codecs.Tiff;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Formats.Raw.Cameras;

namespace Darkraise.Tests.Imaging.Formats.Raw.MediumFormat;

// Small 3FR files: a preview, and the raw picture in its SubIFD.
internal static class HasselbladTestFile
{
    public const int Width = 64;
    public const int Height = 40;

    // The table of the H3D's files: the codes' counts by length, then their values, which are lengths of differences.
    private static ReadOnlySpan<byte> Counts => [0, 2, 1, 4, 2, 3, 1, 1, 1, 1, 1, 0, 0, 0, 0, 0];
    private static ReadOnlySpan<byte> Lengths => [6, 7, 5, 4, 8, 9, 10, 3, 11, 1, 2, 12, 0, 13, 14, 15, 16];

    public static byte[] Build(byte[] samples, int compression, Action<TiffTestDirectory>? change = null)
    {
        var tiff = new TiffTestFile();
        TiffTestDirectory raw = tiff.Page(Width, Height, 16, 1, 32803).Remove(259).Short(259, compression).Strip(samples);
        change?.Invoke(raw);
        TiffTestDirectory first = tiff.Add(tiff.Page(8, 6, 8, 3, 2)).Ascii(271, "Hasselblad").Ascii(272, "Hasselblad Made");
        first.Pointer(330, raw);
        return tiff.Build();
    }

    // The differences of each pair of samples, all shots of the left one first.
    public static byte[] Stream(byte predictor, IEnumerable<int> differences)
    {
        var bits = new BitWords();
        foreach (int[] pair in differences.Chunk(2))
        {
            foreach (int difference in pair)
                PutLength(bits, LengthOf(difference));
            foreach (int difference in pair)
            {
                int length = LengthOf(difference);
                bits.Put((uint)(difference < 0 ? difference - 1 : difference), length);
            }
        }

        return
        [
            0xFF,
            0xD8,
            0xFF,
            0xC3,
            0,
            11,
            16,
            0,
            Height,
            0,
            Width,
            1,
            0,
            0x11,
            0,
            0xFF,
            0xFF,
            0xC4,
            0,
            (byte)(3 + Counts.Length + Lengths.Length),
            0,
            .. Counts,
            .. Lengths,
            0xFF,
            0xDA,
            0,
            8,
            1,
            0,
            0,
            predictor,
            0,
            0,
            .. bits.ToBytes(little: true),
        ];
    }

    public static RawFrame Read(byte[] file) =>
        new HasselbladReader().ReadFrame(ByteSource.FromMemory(file), CameraStream.Context());

    // Differences of the lowest number a camera writes, -32768, have 16 bits, all of them 1.
    private static int LengthOf(int difference) =>
        difference == ushort.MaxValue ? 16
        : difference == 0 ? 0
        : int.Log2(Math.Abs(difference)) + 1;

    private static void PutLength(BitWords bits, int length)
    {
        uint code = 0;
        int place = 0;
        for (int size = 1; size <= Counts.Length; size++, code <<= 1)
        {
            for (int i = 0; i < Counts[size - 1]; i++, code++, place++)
            {
                if (Lengths[place] != length)
                    continue;
                bits.Put(code, size);
                return;
            }
        }
    }
}
