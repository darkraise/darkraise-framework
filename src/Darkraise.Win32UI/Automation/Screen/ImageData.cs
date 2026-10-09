namespace Darkraise.Win32UI.Automation.Screen;

/// <summary>
/// Pixel data for template matching. Stored as BGRA uint array.
/// </summary>
public sealed class ImageData
{
    /// <summary>An empty 0x0 image.</summary>
    public static ImageData Empty { get; } = new([], 0, 0);

    /// <summary>Pixel data in 0xAARRGGBB format, row-major.</summary>
    public uint[] Pixels { get; }

    /// <summary>Width in pixels.</summary>
    public int Width { get; }

    /// <summary>Height in pixels.</summary>
    public int Height { get; }

    public ImageData(uint[] pixels, int width, int height)
    {
        if (pixels.Length != width * height)
            throw new ArgumentException($"Pixel array length {pixels.Length} doesn't match {width}x{height}");
        Pixels = pixels;
        Width = width;
        Height = height;
    }

    /// <summary>Gets a pixel at the specified coordinates.</summary>
    public uint this[int x, int y]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfNegative(x);
            ArgumentOutOfRangeException.ThrowIfNegative(y);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(x, Width);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(y, Height);
            return Pixels[y * Width + x];
        }
    }

    /// <summary>
    /// Creates ImageData from a raw BGRA byte array.
    /// </summary>
    public static ImageData FromBgra(byte[] bgra, int width, int height)
    {
        var pixels = new uint[width * height];
        for (int i = 0; i < pixels.Length; i++)
        {
            int bi = i * 4;
            pixels[i] = (uint)((bgra[bi + 3] << 24) | (bgra[bi + 2] << 16) | (bgra[bi + 1] << 8) | bgra[bi]);
        }
        return new ImageData(pixels, width, height);
    }

    /// <summary>
    /// Creates ImageData from a region of another ImageData.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when the specified sub-image region extends outside the bounds of this image.
    /// </exception>
    public ImageData SubImage(int x, int y, int width, int height)
    {
        if (x < 0 || y < 0 || x + width > Width || y + height > Height)
            throw new ArgumentOutOfRangeException(nameof(x), "Sub-image region exceeds image bounds.");

        var pixels = new uint[width * height];
        for (int row = 0; row < height; row++)
            Array.Copy(Pixels, (y + row) * Width + x, pixels, row * width, width);
        return new ImageData(pixels, width, height);
    }
}
