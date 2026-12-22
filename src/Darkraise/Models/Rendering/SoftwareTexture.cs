using System.Numerics;
using System.Runtime.CompilerServices;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Models.Rendering;

/// <summary>
/// A decoded texture image and its mip chain, RGBA8 as stored: sRGB colour (whose levels are averaged in linear light)
/// or linear data. Samples come back linear.
/// </summary>
public sealed class SoftwareTexture
{
    private readonly Level[] _levels;
    private readonly bool _srgb;

    private SoftwareTexture(Level[] levels, bool srgb)
    {
        _levels = levels;
        _srgb = srgb;
    }

    /// <summary>Whether the texels are sRGB colour; else they are linear data.</summary>
    public bool IsSrgb => _srgb;

    /// <summary>The number of mip levels, the full image first, down to 1 × 1.</summary>
    public int LevelCount => _levels.Length;

    /// <summary>Mip level <paramref name="index"/>: each level halves the one above, rounding down, to at least 1.</summary>
    /// <param name="index">The level, 0 for the full image.</param>
    public TextureLevel GetLevel(int index)
    {
        Level level = _levels[index];
        return new TextureLevel(level.Width, level.Height, level.Texels);
    }

    /// <summary>Builds the texture from an <see cref="PixelFormat.Rgba8"/> buffer.</summary>
    internal static SoftwareTexture Create(PixelBuffer rgba, bool srgb, CancellationToken cancellationToken)
    {
        var texels = new byte[rgba.Width * rgba.Height * 4];
        for (int y = 0; y < rgba.Height; y++)
            rgba.GetRow(0, y)[..(rgba.Width * 4)].CopyTo(texels.AsSpan(y * rgba.Width * 4));
        var levels = new List<Level> { new(rgba.Width, rgba.Height, texels) };
        while (levels[^1].Width > 1 || levels[^1].Height > 1)
        {
            cancellationToken.ThrowIfCancellationRequested();
            levels.Add(Reduce(levels[^1], srgb));
        }

        return new SoftwareTexture([.. levels], srgb);
    }

    /// <summary>The linear RGBA at <paramref name="uv"/>, whose change per pixel across and down the image is given.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal Vector4 Sample(Vector2 uv, Vector2 perPixelX, Vector2 perPixelY, TextureSampler sampler)
    {
        Level top = _levels[0];
        var size = new Vector2(top.Width, top.Height);
        float footprint = MathF.Max((perPixelX * size).Length(), (perPixelY * size).Length());
        float lod = MathF.Log2(footprint);
        float u = Reduce(uv.X, sampler.WrapS);
        float v = Reduce(uv.Y, sampler.WrapT);
        if (!(lod > 0))
            return sampler.MagFilter == TextureFilter.Nearest ? Nearest(0, u, v, sampler) : Bilinear(0, u, v, sampler);

        int last = _levels.Length - 1;
        lod = MathF.Min(lod, last);
        int nearestLevel = (int)MathF.Round(lod);
        int lower = (int)lod;
        int upper = Math.Min(lower + 1, last);
        float blend = lod - lower;
        return sampler.MinFilter switch
        {
            TextureMinFilter.Nearest => Nearest(0, u, v, sampler),
            TextureMinFilter.Linear => Bilinear(0, u, v, sampler),
            TextureMinFilter.NearestMipmapNearest => Nearest(nearestLevel, u, v, sampler),
            TextureMinFilter.LinearMipmapNearest => Bilinear(nearestLevel, u, v, sampler),
            TextureMinFilter.NearestMipmapLinear => Vector4.Lerp(
                Nearest(lower, u, v, sampler),
                Nearest(upper, u, v, sampler),
                blend
            ),
            _ => Vector4.Lerp(Bilinear(lower, u, v, sampler), Bilinear(upper, u, v, sampler), blend),
        };
    }

    private Vector4 Nearest(int level, float u, float v, TextureSampler sampler)
    {
        Level image = _levels[level];
        int x = Wrap((int)MathF.Floor(u * image.Width), image.Width, sampler.WrapS);
        int y = Wrap((int)MathF.Floor(v * image.Height), image.Height, sampler.WrapT);
        return Fetch(image, x, y);
    }

    private Vector4 Bilinear(int level, float u, float v, TextureSampler sampler)
    {
        Level image = _levels[level];
        float tx = (u * image.Width) - 0.5f;
        float ty = (v * image.Height) - 0.5f;
        float fx = MathF.Floor(tx);
        float fy = MathF.Floor(ty);
        int x0 = (int)fx;
        int y0 = (int)fy;
        fx = tx - fx;
        fy = ty - fy;
        int xa = Wrap(x0, image.Width, sampler.WrapS);
        int xb = Wrap(x0 + 1, image.Width, sampler.WrapS);
        int ya = Wrap(y0, image.Height, sampler.WrapT);
        int yb = Wrap(y0 + 1, image.Height, sampler.WrapT);
        Vector4 top = Vector4.Lerp(Fetch(image, xa, ya), Fetch(image, xb, ya), fx);
        Vector4 bottom = Vector4.Lerp(Fetch(image, xa, yb), Fetch(image, xb, yb), fx);
        return Vector4.Lerp(top, bottom, fy);
    }

    private Vector4 Fetch(Level image, int x, int y)
    {
        int offset = ((y * image.Width) + x) * 4;
        byte[] texels = image.Texels;
        return _srgb
            ? new Vector4(
                SrgbEncoding.Decode(texels[offset]),
                SrgbEncoding.Decode(texels[offset + 1]),
                SrgbEncoding.Decode(texels[offset + 2]),
                texels[offset + 3] / 255f
            )
            : new Vector4(texels[offset], texels[offset + 1], texels[offset + 2], texels[offset + 3]) / 255f;
    }

    // Brings a coordinate into one period of its wrap (or just past the edge when clamped), so texel indices stay small.
    private static float Reduce(float coordinate, TextureWrap wrap)
    {
        if (!float.IsFinite(coordinate))
            return 0;
        return wrap switch
        {
            TextureWrap.Repeat => coordinate - MathF.Floor(coordinate),
            TextureWrap.MirroredRepeat => coordinate - (2 * MathF.Floor(coordinate / 2)),
            _ => Math.Clamp(coordinate, -1f, 2f),
        };
    }

    private static int Wrap(int index, int size, TextureWrap wrap)
    {
        switch (wrap)
        {
            case TextureWrap.Repeat:
                return ((index % size) + size) % size;
            case TextureWrap.MirroredRepeat:
                int period = ((index % (2 * size)) + (2 * size)) % (2 * size);
                return period < size ? period : (2 * size) - 1 - period;
            default:
                return Math.Clamp(index, 0, size - 1);
        }
    }

    private static Level Reduce(Level source, bool srgb)
    {
        int width = Math.Max(1, source.Width / 2);
        int height = Math.Max(1, source.Height / 2);
        var texels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            int y0 = Math.Min(2 * y, source.Height - 1);
            int y1 = Math.Min((2 * y) + 1, source.Height - 1);
            for (int x = 0; x < width; x++)
            {
                int x0 = Math.Min(2 * x, source.Width - 1);
                int x1 = Math.Min((2 * x) + 1, source.Width - 1);
                int output = ((y * width) + x) * 4;
                for (int channel = 0; channel < 4; channel++)
                {
                    byte a = source.Texels[(((y0 * source.Width) + x0) * 4) + channel];
                    byte b = source.Texels[(((y0 * source.Width) + x1) * 4) + channel];
                    byte c = source.Texels[(((y1 * source.Width) + x0) * 4) + channel];
                    byte d = source.Texels[(((y1 * source.Width) + x1) * 4) + channel];
                    texels[output + channel] =
                        srgb && channel < 3
                            ? SrgbEncoding.Encode(
                                (
                                    SrgbEncoding.Decode(a)
                                    + SrgbEncoding.Decode(b)
                                    + SrgbEncoding.Decode(c)
                                    + SrgbEncoding.Decode(d)
                                ) / 4
                            )
                            : (byte)((a + b + c + d + 2) / 4);
                }
            }
        }

        return new Level(width, height, texels);
    }

    private sealed record Level(int Width, int Height, byte[] Texels);
}

/// <summary>One mip level of a <see cref="SoftwareTexture"/>.</summary>
/// <param name="Width">The width in texels.</param>
/// <param name="Height">The height in texels.</param>
/// <param name="Texels">RGBA8 rows, top first, with no padding.</param>
public readonly record struct TextureLevel(int Width, int Height, ReadOnlyMemory<byte> Texels);
