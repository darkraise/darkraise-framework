using System.Text;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Testing;

public sealed record GifTestFrame(int DelayCs, int Disposal, byte[] BgraStraight);

public sealed record GifTestImage(SizeI Size, int? LoopCount, IReadOnlyList<GifTestFrame> Frames);

// One image as written: its descriptor, local table, graphic control fields and raw (not deinterlaced) indices.
public sealed record GifListedFrame(
    int X,
    int Y,
    int Width,
    int Height,
    bool Interlaced,
    byte[]? LocalTable,
    int Disposal,
    int TransparentIndex,
    int DelayCs,
    int MinimumCodeSize,
    byte[] Indices
);

// An application extension: the 11-byte identifier and authentication code, then every byte up to the block
// terminator, sub-block length bytes included.
public sealed record GifListedBlock(string Identifier, byte[] Payload);

public sealed record GifListing(
    SizeI Screen,
    byte[]? GlobalTable,
    int BackgroundIndex,
    int? NetscapeCount,
    IReadOnlyList<GifListedBlock> Applications,
    IReadOnlyList<GifListedFrame> Frames
);

/// <summary>
/// A small, portable GIF decoder for tests. Each returned frame is the whole canvas after that image is drawn,
/// honouring the previous frame's disposal method; transparent pixels are (0, 0, 0, 0).
/// </summary>
public static class GifTestReader
{
    public static GifTestImage Read(ReadOnlySpan<byte> file)
    {
        byte[] d = file.ToArray();
        string signature = d.Length >= 6 ? Encoding.ASCII.GetString(d, 0, 6) : "";
        if (signature is not ("GIF89a" or "GIF87a"))
            throw new InvalidDataException("Not a GIF.");
        int width = U16(d, 6),
            height = U16(d, 8);
        byte packed = d[10];
        int pos = 13;
        byte[]? global = null;
        if ((packed & 0x80) != 0)
        {
            int n = 3 << ((packed & 7) + 1);
            global = d[pos..(pos + n)];
            pos += n;
        }

        var canvas = new byte[width * height * 4];
        var frames = new List<GifTestFrame>();
        int? loop = null;
        int delay = 0,
            disposal = 0,
            transparent = -1;
        while (pos < d.Length)
        {
            byte block = d[pos++];
            if (block == 0x3B)
                break;
            if (block == 0x21)
            {
                byte label = d[pos++];
                if (label == 0xF9)
                {
                    int size = d[pos++];
                    byte flags = d[pos];
                    disposal = (flags >> 2) & 7;
                    delay = U16(d, pos + 1);
                    transparent = (flags & 1) != 0 ? d[pos + 3] : -1;
                    pos += size + 1;
                    continue;
                }
                int first = d[pos++];
                bool netscape = label == 0xFF && first == 11 && Encoding.ASCII.GetString(d, pos, 11) == "NETSCAPE2.0";
                pos += first;
                while (d[pos] != 0)
                {
                    int len = d[pos];
                    if (netscape && len >= 3 && d[pos + 1] == 1)
                        loop = U16(d, pos + 2);
                    pos += len + 1;
                }
                pos++;
                continue;
            }
            if (block != 0x2C)
                throw new InvalidDataException($"Unexpected block 0x{block:X2}.");

            int left = U16(d, pos),
                top = U16(d, pos + 2),
                w = U16(d, pos + 4),
                h = U16(d, pos + 6);
            byte imagePacked = d[pos + 8];
            pos += 9;
            byte[]? table = global;
            if ((imagePacked & 0x80) != 0)
            {
                int n = 3 << ((imagePacked & 7) + 1);
                table = d[pos..(pos + n)];
                pos += n;
            }
            if (table is null)
                throw new InvalidDataException("No colour table.");
            if ((imagePacked & 0x40) != 0)
                throw new NotSupportedException("Interlaced GIFs are not read.");
            int minCode = d[pos++];
            var compressed = new List<byte>();
            while (d[pos] != 0)
            {
                int len = d[pos];
                compressed.AddRange(d[(pos + 1)..(pos + 1 + len)]);
                pos += len + 1;
            }
            pos++;
            byte[] indices = Lzw(compressed.ToArray(), minCode, w * h);

            byte[]? before = disposal == 3 ? (byte[])canvas.Clone() : null;
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int index = indices[(y * w) + x];
                    if (index == transparent)
                        continue;
                    int o = (((top + y) * width) + left + x) * 4;
                    canvas[o] = table[(index * 3) + 2];
                    canvas[o + 1] = table[(index * 3) + 1];
                    canvas[o + 2] = table[index * 3];
                    canvas[o + 3] = 255;
                }
            }
            frames.Add(new GifTestFrame(delay, disposal, (byte[])canvas.Clone()));
            if (disposal == 2)
            {
                for (int y = 0; y < h; y++)
                    Array.Clear(canvas, (((top + y) * width) + left) * 4, w * 4);
            }
            else if (disposal == 3 && before is not null)
            {
                Array.Copy(before, canvas, canvas.Length);
            }
            delay = 0;
            disposal = 0;
            transparent = -1;
        }
        return new GifTestImage(new SizeI(width, height), loop, frames);
    }

    /// <summary>Lists a GIF's blocks as written, without compositing.</summary>
    public static GifListing List(ReadOnlySpan<byte> file)
    {
        byte[] d = file.ToArray();
        string signature = d.Length >= 6 ? Encoding.ASCII.GetString(d, 0, 6) : "";
        if (signature is not ("GIF89a" or "GIF87a"))
            throw new InvalidDataException("Not a GIF.");
        var screen = new SizeI(U16(d, 6), U16(d, 8));
        byte packed = d[10];
        int background = d[11];
        int pos = 13;
        byte[]? global = null;
        if ((packed & 0x80) != 0)
        {
            int n = 3 << ((packed & 7) + 1);
            global = d[pos..(pos + n)];
            pos += n;
        }

        var applications = new List<GifListedBlock>();
        var frames = new List<GifListedFrame>();
        int? netscape = null;
        int delay = 0,
            disposal = 0,
            transparent = -1;
        while (pos < d.Length)
        {
            byte block = d[pos++];
            if (block == 0x3B)
                break;
            if (block == 0x21)
            {
                byte label = d[pos++];
                if (label == 0xF9)
                {
                    int size = d[pos++];
                    byte flags = d[pos];
                    disposal = (flags >> 2) & 7;
                    delay = U16(d, pos + 1);
                    transparent = (flags & 1) != 0 ? d[pos + 3] : -1;
                    pos += size + 1;
                    continue;
                }
                int first = d[pos++];
                string? identifier = label == 0xFF && first == 11 ? Encoding.ASCII.GetString(d, pos, 11) : null;
                pos += first;
                int payloadStart = pos;
                while (d[pos] != 0)
                {
                    int len = d[pos];
                    if (identifier == "NETSCAPE2.0" && len >= 3 && d[pos + 1] == 1)
                        netscape = U16(d, pos + 2);
                    pos += len + 1;
                }
                if (identifier is not null)
                    applications.Add(new GifListedBlock(identifier, d[payloadStart..pos]));
                pos++;
                continue;
            }
            if (block != 0x2C)
                throw new InvalidDataException($"Unexpected block 0x{block:X2}.");

            int left = U16(d, pos),
                top = U16(d, pos + 2),
                w = U16(d, pos + 4),
                h = U16(d, pos + 6);
            byte imagePacked = d[pos + 8];
            pos += 9;
            byte[]? local = null;
            if ((imagePacked & 0x80) != 0)
            {
                int n = 3 << ((imagePacked & 7) + 1);
                local = d[pos..(pos + n)];
                pos += n;
            }
            int minCode = d[pos++];
            var compressed = new List<byte>();
            while (d[pos] != 0)
            {
                int len = d[pos];
                compressed.AddRange(d[(pos + 1)..(pos + 1 + len)]);
                pos += len + 1;
            }
            pos++;
            byte[] indices = Lzw(compressed.ToArray(), minCode, w * h);
            frames.Add(
                new GifListedFrame(
                    left,
                    top,
                    w,
                    h,
                    (imagePacked & 0x40) != 0,
                    local,
                    disposal,
                    transparent,
                    delay,
                    minCode,
                    indices
                )
            );
            delay = 0;
            disposal = 0;
            transparent = -1;
        }
        return new GifListing(screen, global, background, netscape, applications, frames);
    }

    private static int U16(byte[] d, int at) => d[at] | (d[at + 1] << 8);

    private static byte[] Lzw(byte[] data, int minCodeSize, int pixelCount)
    {
        int clear = 1 << minCodeSize,
            end = clear + 1;
        var prefix = new int[4096];
        var suffix = new byte[4096];
        var stack = new byte[4097];
        var output = new byte[pixelCount];
        int outPos = 0,
            codeSize = minCodeSize + 1,
            next = end + 1,
            prev = -1,
            bitBuffer = 0,
            bitCount = 0,
            pos = 0;
        byte first = 0;
        bool finished = false;
        while (!finished)
        {
            while (bitCount < codeSize)
            {
                if (pos >= data.Length)
                {
                    finished = true;
                    break;
                }
                bitBuffer |= data[pos++] << bitCount;
                bitCount += 8;
            }
            if (finished)
                break;
            int code = bitBuffer & ((1 << codeSize) - 1);
            bitBuffer >>= codeSize;
            bitCount -= codeSize;
            if (code == clear)
            {
                codeSize = minCodeSize + 1;
                next = end + 1;
                prev = -1;
                continue;
            }
            if (code == end)
                break;
            if (prev == -1)
            {
                if (code >= clear)
                    throw new InvalidDataException("Bad first code.");
                if (outPos < pixelCount)
                    output[outPos++] = (byte)code;
                first = (byte)code;
                prev = code;
                continue;
            }
            int current = code;
            int sp = 0;
            if (code >= next)
            {
                if (code > next)
                    throw new InvalidDataException("Code beyond the table.");
                stack[sp++] = first;
                current = prev;
            }
            while (current >= clear)
            {
                stack[sp++] = suffix[current];
                current = prefix[current];
            }
            first = (byte)current;
            stack[sp++] = first;
            while (sp > 0)
            {
                sp--;
                if (outPos < pixelCount)
                    output[outPos++] = stack[sp];
            }
            if (next < 4096)
            {
                prefix[next] = prev;
                suffix[next] = first;
                next++;
                if (next == (1 << codeSize) && codeSize < 12)
                    codeSize++;
            }
            prev = code;
        }
        if (outPos != pixelCount)
            throw new InvalidDataException($"LZW stream held {outPos} of {pixelCount} pixels.");
        return output;
    }
}
