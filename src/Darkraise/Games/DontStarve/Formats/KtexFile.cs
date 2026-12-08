namespace Darkraise.Games.DontStarve.Formats;

using Darkraise.Games.DontStarve.Anim;

public enum KtexAlpha
{
    Straight,
    Premultiplied,
}

public sealed record KtexMip(int Width, int Height, int Pitch, byte[] Data);

/// <summary>One mip level as top-down RGBA8.</summary>
public readonly record struct KtexLevel(int Width, int Height, byte[] Rgba);

/// <summary>A KTEX container exactly as stored: the raw header word and every mip's bytes.</summary>
public sealed class KtexFile
{
    public uint Header { get; set; }
    public KtexPixelFormat Format => (KtexPixelFormat)((Header >> 4) & 0x1F);
    public List<KtexMip> Mips { get; } = [];

    public static KtexFile Parse(byte[] bytes)
    {
        var r = new KleiReader(bytes);
        r.Magic("KTEX");
        var file = new KtexFile { Header = r.U32("header") };
        int count = (int)((file.Header >> 13) & 0x1F);
        if (count == 0)
            throw new DstFormatException(4, "KTEX header lists no mip levels");
        var heads = new (int W, int H, int P, uint Size)[count];
        for (int i = 0; i < count; i++)
            heads[i] = (r.U16("mip width"), r.U16("mip height"), r.U16("mip pitch"), r.U32("mip size"));
        foreach (var (w, h, p, size) in heads)
        {
            if (size > int.MaxValue)
                throw new DstFormatException(r.Offset, $"mip size {size} is too large");
            file.Mips.Add(new KtexMip(w, h, p, r.Bytes((int)size, "mip data")));
        }
        r.End();
        return file;
    }

    public byte[] ToBytes()
    {
        if (Mips.Count is 0 or > 31)
            throw new InvalidOperationException($"A KTEX holds 1-31 mip levels; this one has {Mips.Count}.");
        var w = new KleiWriter();
        w.Raw("KTEX"u8);
        w.U32((Header & ~(0x1Fu << 13)) | ((uint)Mips.Count << 13));
        foreach (var m in Mips)
        {
            w.U16(checked((ushort)m.Width));
            w.U16(checked((ushort)m.Height));
            w.U16(checked((ushort)m.Pitch));
            w.U32((uint)m.Data.Length);
        }
        foreach (var m in Mips)
            w.Raw(m.Data);
        return w.ToArray();
    }

    public byte[] Decode(int level, KtexAlpha alpha)
    {
        var m = Mips[level];
        byte[] stored =
            KtexPixels.DecodeStored(Format, m.Data, m.Width, m.Height, m.Pitch)
            ?? throw new NotSupportedException($"KTEX pixel format {Format} does not decode.");
        byte[] rgba = KtexPixels.Flip(stored, m.Width, m.Height);
        if (alpha == KtexAlpha.Straight)
            KtexPixels.Demultiply(rgba);
        return rgba;
    }

    public static KtexFile FromLevels(KtexPixelFormat format, IReadOnlyList<KtexLevel> premultipliedLevels)
    {
        var file = new KtexFile
        {
            Header = (((uint)format & 0x1F) << 4) | (1u << 9) | ((uint)premultipliedLevels.Count << 13) | (0xFFFu << 20),
        };
        // Levels encode independently; they are added in order afterwards.
        var data = new byte[premultipliedLevels.Count][];
        Parallel.For(
            0,
            data.Length,
            i =>
            {
                var l = premultipliedLevels[i];
                data[i] = KtexPixels.EncodeStored(format, KtexPixels.Flip(l.Rgba, l.Width, l.Height), l.Width, l.Height);
            }
        );
        for (int i = 0; i < data.Length; i++)
        {
            var l = premultipliedLevels[i];
            file.Mips.Add(new KtexMip(l.Width, l.Height, KtexPixels.Pitch(format, l.Width), data[i]));
        }
        return file;
    }
}

/// <summary>Pixel conversions in stored orientation (rows bottom-up, as in the file).</summary>
internal static class KtexPixels
{
    public static byte[]? DecodeStored(KtexPixelFormat format, ReadOnlySpan<byte> data, int width, int height, int pitch) =>
        format switch
        {
            KtexPixelFormat.Dxt1 => BlockCompression.DecodeBc1(data, width, height),
            KtexPixelFormat.Dxt3 => BlockCompression.DecodeBc2(data, width, height),
            KtexPixelFormat.Dxt5 => BlockCompression.DecodeBc3(data, width, height),
            KtexPixelFormat.Rgba => DecodeRaw(data, width, height, pitch, 4),
            KtexPixelFormat.Rgb => DecodeRaw(data, width, height, pitch, 3),
            _ => null,
        };

    public static byte[] EncodeStored(KtexPixelFormat format, byte[] stored, int width, int height) =>
        format switch
        {
            KtexPixelFormat.Dxt1 => BlockCompression.EncodeBc1(stored, width, height),
            KtexPixelFormat.Dxt3 => BlockCompression.EncodeBc2(stored, width, height),
            KtexPixelFormat.Dxt5 => BlockCompression.EncodeBc3(stored, width, height),
            KtexPixelFormat.Rgba => EncodeRaw(stored, width, height, 4),
            KtexPixelFormat.Rgb => EncodeRaw(stored, width, height, 3),
            _ => throw new NotSupportedException($"KTEX pixel format {format} does not encode."),
        };

    public static int Pitch(KtexPixelFormat format, int width) =>
        format switch
        {
            KtexPixelFormat.Rgba => width * 4,
            KtexPixelFormat.Rgb => width * 3,
            KtexPixelFormat.Dxt1 => (width + 3) / 4 * 8,
            _ => (width + 3) / 4 * 16,
        };

    // Klei raw textures store red first, 3 or 4 bytes a pixel: ktech decodes the 4-byte sample to the same colours, and
    // read blue-first the colour cubes (every vanilla RGB texture) give blue dusks and orange nights.
    private static byte[] DecodeRaw(ReadOnlySpan<byte> data, int width, int height, int pitch, int bpp)
    {
        var rgba = new byte[width * height * 4];
        int stride = pitch >= width * bpp ? pitch : width * bpp;
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int s = y * stride + x * bpp,
                d = (y * width + x) * 4;
            if (s + bpp > data.Length)
                return rgba;
            rgba[d] = data[s];
            rgba[d + 1] = data[s + 1];
            rgba[d + 2] = data[s + 2];
            rgba[d + 3] = bpp == 4 ? data[s + 3] : (byte)255;
        }
        return rgba;
    }

    private static byte[] EncodeRaw(byte[] rgba, int width, int height, int bpp)
    {
        var data = new byte[width * height * bpp];
        for (int p = 0; p < width * height; p++)
        {
            data[p * bpp] = rgba[p * 4];
            data[p * bpp + 1] = rgba[p * 4 + 1];
            data[p * bpp + 2] = rgba[p * 4 + 2];
            if (bpp == 4)
                data[p * bpp + 3] = rgba[p * 4 + 3];
        }
        return data;
    }

    public static byte[] Flip(byte[] rgba, int width, int height)
    {
        int stride = width * 4;
        var outp = new byte[rgba.Length];
        for (int y = 0; y < height; y++)
            Array.Copy(rgba, y * stride, outp, (height - 1 - y) * stride, stride);
        return outp;
    }

    // Klei's compiler and ktech premultiply colour by alpha on write; a straight-alpha reader divides it back out.
    public static void Demultiply(byte[] rgba)
    {
        for (int i = 0; i + 3 < rgba.Length; i += 4)
        {
            int a = rgba[i + 3];
            if (a is 0 or 255)
                continue;
            for (int c = 0; c < 3; c++)
                rgba[i + c] = (byte)Math.Min(255, (rgba[i + c] * 255 + a / 2) / a);
        }
    }

    public static void Premultiply(byte[] rgba)
    {
        for (int i = 0; i + 3 < rgba.Length; i += 4)
        {
            int a = rgba[i + 3];
            if (a == 255)
                continue;
            for (int c = 0; c < 3; c++)
                rgba[i + c] = (byte)((rgba[i + c] * a + 127) / 255);
        }
    }
}
