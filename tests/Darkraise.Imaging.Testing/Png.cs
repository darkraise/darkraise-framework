using System.Buffers.Binary;
using System.IO.Compression;

namespace Darkraise.Imaging.Testing;

public static class Png
{
    private static ReadOnlySpan<byte> Signature => [137, 80, 78, 71, 13, 10, 26, 10];

    public static PixelBuffer Decode(string path) => Decode(File.ReadAllBytes(path));

    public static PixelBuffer Decode(ReadOnlySpan<byte> file)
    {
        if (!file[..8].SequenceEqual(Signature))
            throw new InvalidDataException("Not a PNG.");
        int pos = 8,
            width = 0,
            height = 0,
            bitDepth = 0,
            colorType = 0;
        using var idat = new MemoryStream();
        while (pos < file.Length)
        {
            int len = BinaryPrimitives.ReadInt32BigEndian(file[pos..]);
            string type = System.Text.Encoding.ASCII.GetString(file.Slice(pos + 4, 4));
            var data = file.Slice(pos + 8, len);
            if (type == "IHDR")
            {
                width = BinaryPrimitives.ReadInt32BigEndian(data);
                height = BinaryPrimitives.ReadInt32BigEndian(data[4..]);
                bitDepth = data[8];
                colorType = data[9];
                if (data[12] != 0)
                    throw new NotSupportedException("Interlaced PNG unsupported.");
            }
            else if (type == "IDAT")
                idat.Write(data);
            else if (type == "IEND")
                break;
            pos += 12 + len; // len(4) + type(4) + data + crc(4)
        }

        int fileChannels = colorType switch
        {
            0 => 1,
            2 => 3,
            6 => 4,
            _ => throw new NotSupportedException($"colorType {colorType}"),
        };
        var depth = bitDepth == 16 ? BitDepth.Sixteen : BitDepth.Eight;
        int bps = bitDepth == 16 ? 2 : 1;
        int rowBytes = width * fileChannels * bps;

        idat.Position = 0;
        using var z = new ZLibStream(idat, CompressionMode.Decompress);
        var raw = new byte[(rowBytes + 1) * height];
        for (int done = 0, n; done < raw.Length; done += n)
            if ((n = z.Read(raw, done, raw.Length - done)) == 0)
                break;

        Unfilter(raw, height, fileChannels, bps, rowBytes);

        int outChannels = colorType == 0 ? 1 : 4;
        var img = PixelBuffer.Allocate(width, height, outChannels, depth);
        int max = bitDepth == 16 ? 65535 : 255;
        for (int y = 0; y < height; y++)
        {
            int r = y * (rowBytes + 1) + 1;
            for (int x = 0; x < width; x++)
            for (int c = 0; c < outChannels; c++)
            {
                int sc = colorType == 2 && c == 3 ? -1 : c; // synth alpha for truecolour
                int v =
                    sc < 0 ? max
                    : bps == 2
                        ? (raw[r + (x * fileChannels + sc) * 2] << 8)
                            | raw[r + (x * fileChannels + sc) * 2 + 1]
                    : raw[r + x * fileChannels + sc];
                img.SetSample(x, y, c, v);
            }
        }
        return img;
    }

    private static void Unfilter(byte[] raw, int height, int channels, int bps, int rowBytes)
    {
        int bpp = channels * bps;
        for (int y = 0; y < height; y++)
        {
            int rs = y * (rowBytes + 1);
            byte filter = raw[rs];
            for (int i = 0; i < rowBytes; i++)
            {
                int cur = rs + 1 + i;
                int a = i >= bpp ? raw[cur - bpp] : 0;
                int b = y > 0 ? raw[cur - (rowBytes + 1)] : 0;
                int c = (y > 0 && i >= bpp) ? raw[cur - (rowBytes + 1) - bpp] : 0;
                raw[cur] = (byte)(
                    (
                        raw[cur]
                        + filter switch
                        {
                            1 => a,
                            2 => b,
                            3 => (a + b) / 2,
                            4 => Paeth(a, b, c),
                            _ => 0,
                        }
                    ) & 0xFF
                );
            }
        }
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c,
            pa = Math.Abs(p - a),
            pb = Math.Abs(p - b),
            pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a
            : pb <= pc ? b
            : c;
    }

    public static void Encode(in PixelBuffer image, string path)
    {
        // Only 1 channel (grayscale, colour type 0) and 4 channels (RGBA, colour type 6) map to a
        // valid IHDR here; any other count would write a header that disagrees with the row data.
        if (image.Channels is not (1 or 4))
            throw new NotSupportedException(
                $"PNG encode supports 1 or 4 channels, got {image.Channels}."
            );

        int colorType = image.Channels == 1 ? 0 : 6;
        int bps = image.Depth == BitDepth.Sixteen ? 2 : 1;
        int rowBytes = image.Width * image.Channels * bps;
        var raw = new byte[(rowBytes + 1) * image.Height]; // filter byte 0 (None) per row
        for (int y = 0; y < image.Height; y++)
        {
            int r = y * (rowBytes + 1) + 1;
            for (int x = 0; x < image.Width; x++)
            for (int c = 0; c < image.Channels; c++)
            {
                int v = image.SampleAt(x, y, c);
                if (bps == 2)
                {
                    raw[r++] = (byte)(v >> 8);
                    raw[r++] = (byte)(v & 0xFF);
                }
                else
                    raw[r++] = (byte)v;
            }
        }

        using var fs = File.Create(path);
        fs.Write(Signature);
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, image.Width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), image.Height);
        ihdr[8] = (byte)(image.Depth == BitDepth.Sixteen ? 16 : 8);
        ihdr[9] = (byte)colorType;
        WriteChunk(fs, "IHDR", ihdr);

        using var comp = new MemoryStream();
        using (var z = new ZLibStream(comp, CompressionLevel.Optimal, leaveOpen: true))
            z.Write(raw);
        WriteChunk(fs, "IDAT", comp.ToArray());
        WriteChunk(fs, "IEND", []);
    }

    private static void WriteChunk(Stream fs, string type, byte[] data)
    {
        Span<byte> hdr = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(hdr, data.Length);
        fs.Write(hdr);
        var t = System.Text.Encoding.ASCII.GetBytes(type);
        fs.Write(t);
        fs.Write(data);
        BinaryPrimitives.WriteUInt32BigEndian(hdr, Crc32(t, data));
        fs.Write(hdr);
    }

    private static uint Crc32(byte[] type, byte[] data)
    {
        uint c = 0xFFFFFFFF;
        foreach (var chunk in new[] { type, data })
        foreach (byte b in chunk)
        {
            c ^= b;
            for (int k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        }
        return c ^ 0xFFFFFFFF;
    }
}
