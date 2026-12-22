namespace Darkraise.Imaging.Testing;

// Puts an ICC profile into a JPEG as APP2 ICC_PROFILE segments directly after SOI. A segment's length field is 16
// bits, so each holds at most 65,519 profile bytes after the signature, its 1-based number and the segment count.
public static class JpegIccFixture
{
    private const int MaxChunk = 65_535 - 2 - 12 - 2;

    public static byte[] WithProfile(byte[] jpeg, ReadOnlySpan<byte> icc)
    {
        ArgumentNullException.ThrowIfNull(jpeg);
        if (jpeg.Length < 2 || jpeg[0] != 0xFF || jpeg[1] != 0xD8)
            throw new ArgumentException("Not a JPEG: it does not start with SOI.", nameof(jpeg));
        int count = (icc.Length + MaxChunk - 1) / MaxChunk;
        if (count is < 1 or > 255)
            throw new ArgumentException($"A profile of {icc.Length} bytes does not fit 1 to 255 segments.", nameof(icc));

        using var output = new MemoryStream(jpeg.Length + icc.Length + (count * 18));
        output.Write(jpeg, 0, 2);
        for (int i = 0; i < count; i++)
        {
            int start = i * MaxChunk;
            ReadOnlySpan<byte> chunk = icc.Slice(start, Math.Min(MaxChunk, icc.Length - start));
            int length = 2 + 12 + 2 + chunk.Length;
            output.Write([0xFF, 0xE2, (byte)(length >> 8), (byte)length]);
            output.Write("ICC_PROFILE\0"u8);
            output.Write([(byte)(i + 1), (byte)count]);
            output.Write(chunk);
        }
        output.Write(jpeg, 2, jpeg.Length - 2);
        return output.ToArray();
    }
}
