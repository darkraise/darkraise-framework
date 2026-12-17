using System.Runtime.InteropServices;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Textures;

// The texture tools' working form: straight-alpha RGBA floats, 0 to 1 for integer formats, four per pixel. Every
// interleaved gray or RGB format converts in and out through PixelConverter; a format it cannot write (CMYK) comes
// back as Rgba8.
internal static class TexturePixels
{
    public const int Channels = 4;

    private const float ByteScale = 1f / 255f;
    private const int ParallelPixels = 1 << 15;

    // The format a tool's result takes for a source of the given format.
    public static PixelFormat OutputFormat(PixelFormat source) =>
        PixelConverter.CanConvert(PixelFormat.RgbaFloat, source) ? source : PixelFormat.Rgba8;

    public static void CheckReadable(PixelBuffer buffer, string name)
    {
        ArgumentNullException.ThrowIfNull(buffer, name);
        if (!PixelConverter.CanConvert(buffer.Format, PixelFormat.RgbaFloat))
            throw new NotSupportedException(
                $"The texture tools read interleaved gray, RGB and CMYK formats, not {buffer.Format}."
            );
    }

    // Runs body(y) for every row, in parallel when the image is large enough to pay for it.
    public static void Rows(int width, int height, Action<int> body, CancellationToken cancellationToken = default)
    {
        if ((long)width * height < ParallelPixels || height < 2)
        {
            for (int y = 0; y < height; y++)
            {
                if ((y & 63) == 0)
                    cancellationToken.ThrowIfCancellationRequested();
                body(y);
            }
            return;
        }
        try
        {
            Parallel.For(0, height, new ParallelOptions { CancellationToken = cancellationToken }, body);
        }
        catch (AggregateException failure) when (failure.InnerExceptions.Count == 1)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure.InnerExceptions[0]).Throw();
        }
    }

    public static void ReadRow(PixelBuffer buffer, int y, Span<float> rgba)
    {
        PixelFormat format = buffer.Format;
        int width = buffer.Width;
        ReadOnlySpan<byte> row = buffer.GetRow(0, y);
        if (format == PixelFormat.Rgba8 || format == PixelFormat.Bgra8)
        {
            int red = format == PixelFormat.Rgba8 ? 0 : 2;
            for (int x = 0; x < width; x++)
            {
                int p = x * 4;
                rgba[p] = row[p + red] * ByteScale;
                rgba[p + 1] = row[p + 1] * ByteScale;
                rgba[p + 2] = row[p + 2 - red] * ByteScale;
                rgba[p + 3] = row[p + 3] * ByteScale;
            }
            return;
        }
        PixelConverter.ConvertRows(
            format,
            row,
            row.Length,
            PixelFormat.RgbaFloat,
            MemoryMarshal.AsBytes(rgba[..(width * Channels)]),
            width * Channels * sizeof(float),
            width,
            1
        );
    }

    public static void WriteRow(PixelBuffer buffer, int y, Span<float> rgba)
    {
        PixelFormat format = buffer.Format;
        int width = buffer.Width;
        Span<byte> row = buffer.GetRow(0, y);
        if (format == PixelFormat.Rgba8 || format == PixelFormat.Bgra8)
        {
            int red = format == PixelFormat.Rgba8 ? 0 : 2;
            for (int x = 0; x < width; x++)
            {
                int p = x * 4;
                row[p + red] = ToByte(rgba[p]);
                row[p + 1] = ToByte(rgba[p + 1]);
                row[p + 2 - red] = ToByte(rgba[p + 2]);
                row[p + 3] = ToByte(rgba[p + 3]);
            }
            return;
        }
        if (format.SampleType is SampleType.UInt8 or SampleType.UInt16)
        {
            // An integer target clamps; a NaN would not survive the converter's clamp.
            Span<float> values = rgba[..(width * Channels)];
            for (int i = 0; i < values.Length; i++)
                values[i] = Saturate(values[i]);
        }
        PixelConverter.ConvertRows(
            PixelFormat.RgbaFloat,
            MemoryMarshal.AsBytes(rgba[..(width * Channels)]),
            width * Channels * sizeof(float),
            format,
            row,
            row.Length,
            width,
            1
        );
    }

    public static float[] ReadAll(PixelBuffer buffer, CancellationToken cancellationToken = default)
    {
        int width = buffer.Width;
        int height = buffer.Height;
        float[] pixels = new float[checked(width * height * Channels)];
        Rows(width, height, y => ReadRow(buffer, y, pixels.AsSpan(y * width * Channels, width * Channels)), cancellationToken);
        return pixels;
    }

    // A new buffer of the given format from working pixels, which integer formats clamp in place.
    public static PixelBuffer WriteAll(
        float[] pixels,
        int width,
        int height,
        PixelFormat format,
        PixelBuffer? tagsFrom = null,
        CancellationToken cancellationToken = default
    )
    {
        PixelBuffer result = PixelBuffer.Allocate(width, height, format);
        try
        {
            Rows(
                width,
                height,
                y => WriteRow(result, y, pixels.AsSpan(y * width * Channels, width * Channels)),
                cancellationToken
            );
            CopyTags(tagsFrom, result);
            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }

    // A new buffer of the source's output format whose every row is the source's row after `kernel` changed it.
    public static PixelBuffer Map(PixelBuffer source, RowKernel kernel, CancellationToken cancellationToken = default)
    {
        CheckReadable(source, nameof(source));
        int width = source.Width;
        int height = source.Height;
        PixelBuffer result = PixelBuffer.Allocate(width, height, OutputFormat(source.Format));
        try
        {
            Rows(
                width,
                height,
                y =>
                {
                    float[] row = System.Buffers.ArrayPool<float>.Shared.Rent(width * Channels);
                    try
                    {
                        Span<float> pixels = row.AsSpan(0, width * Channels);
                        ReadRow(source, y, pixels);
                        kernel(pixels, y);
                        WriteRow(result, y, pixels);
                    }
                    finally
                    {
                        System.Buffers.ArrayPool<float>.Shared.Return(row);
                    }
                },
                cancellationToken
            );
            CopyTags(source, result);
            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }

    public static void CopyTags(PixelBuffer? from, PixelBuffer to)
    {
        if (from is null)
            return;
        to.IccProfile = from.IccProfile;
        to.Orientation = from.Orientation;
    }

    public static float Saturate(float value) => value >= 0f ? (value <= 1f ? value : 1f) : 0f;

    public static byte ToByte(float value) => (byte)((Saturate(value) * 255f) + 0.5f);

    public static float Luminance(float r, float g, float b) => (0.2126f * r) + (0.7152f * g) + (0.0722f * b);

    public static float SmoothStep(float t)
    {
        t = Saturate(t);
        return t * t * (3f - (2f * t));
    }

    public static int Wrap(int value, int size)
    {
        int m = value % size;
        return m < 0 ? m + size : m;
    }

    public delegate void RowKernel(Span<float> rgba, int y);
}
