using System.Buffers.Binary;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.GoPro;
using Darkraise.IO;

namespace Darkraise.Tests.Imaging.Formats.Raw.GoPro;

// A cut of conformance/raw-vendor-gopro as bytes to change: the camera's file up to the end of its samples.
internal sealed class GprFile
{
    // Where the stream lies in both HERO7 cuts, and the fields of the directory that state the picture's size.
    public const int StreamOffset = 14622;
    private static readonly int[] s_widths = [30, 186];
    private static readonly int[] s_heights = [42, 198];

    public GprFile(string id)
    {
        using IByteSource source = Case(id).Open();
        (int offset, int length) = Assert.Single(Case(id).Ranges);
        Bytes = new byte[length];
        Assert.Equal((0, length), (offset, source.ReadAt(0, Bytes)));
    }

    public byte[] Bytes { get; private set; }

    public static VendorCase Case(string id) => VendorCase.Load("gopro").Single(item => item.Id == id);

    // The pair of a tag and its value at a place in the stream.
    public GprFile Pair(int at, int tag, int value)
    {
        Span<byte> pair = Bytes.AsSpan(StreamOffset + at, 4);
        BinaryPrimitives.WriteInt16BigEndian(pair, (short)tag);
        BinaryPrimitives.WriteUInt16BigEndian(pair[2..], (ushort)value);
        return this;
    }

    public GprFile End(ReadOnlySpan<byte> stream)
    {
        Bytes = [.. Bytes.AsSpan(0, StreamOffset), .. stream];
        return this;
    }

    public GprFile Size(uint width, uint height)
    {
        foreach (int at in s_widths)
            BinaryPrimitives.WriteUInt32LittleEndian(Bytes.AsSpan(at), width);
        foreach (int at in s_heights)
            BinaryPrimitives.WriteUInt32LittleEndian(Bytes.AsSpan(at), height);
        return Pair(8, 20, (int)width).Pair(12, 21, (int)height);
    }

    public void Decode(RawFrame frame, RawDecodeContext context) =>
        Vc5Decoder.Decode(
            ByteSource.FromMemory(Bytes),
            StreamOffset,
            Bytes.Length - StreamOffset,
            new RawMosaic(2, 2, [0, 1, 1, 2]),
            frame,
            context
        );
}
