using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics;

/// <summary>
/// A picture, with its top left corner at the origin and each of its pixels one unit wide. The pixels are copied when the paint
/// is made and used as they are: no colour profile is applied and the orientation is left alone. A pattern of tiles is a
/// picture of one tile with <see cref="TileMode.Repeat"/>.
/// </summary>
public sealed class ImagePaint : Paint
{
    // Past this distance a pixel's place in the picture is no longer an int.
    private const double Far = 1 << 30;

    private readonly ImageLevel _full;
    private readonly Lazy<ImageLevel[]> _levels;

    /// <summary>Creates the paint.</summary>
    /// <param name="image">The picture, interleaved gray, RGB or CMYK.</param>
    /// <param name="horizontal">What is painted left and right of the picture.</param>
    /// <param name="vertical">What is painted above and below it.</param>
    /// <param name="sampling">How the picture is read between its pixels.</param>
    /// <exception cref="NotSupportedException">The picture's format cannot be read.</exception>
    /// <exception cref="ImageLimitExceededException">The picture's pixels do not fit into one array.</exception>
    public ImagePaint(
        PixelBuffer image,
        TileMode horizontal = TileMode.None,
        TileMode vertical = TileMode.None,
        ImageSampling sampling = ImageSampling.Linear
    )
    {
        ArgumentNullException.ThrowIfNull(image);
        Horizontal = Checked(horizontal, nameof(horizontal));
        Vertical = Checked(vertical, nameof(vertical));
        if (sampling is < ImageSampling.Linear or > ImageSampling.Nearest)
            throw new ArgumentOutOfRangeException(nameof(sampling), sampling, "The sampling is one of the enumeration's values.");
        Sampling = sampling;
        _full = ImageLevel.Read(image);
        _levels = new Lazy<ImageLevel[]>(() => ImageLevel.Halve(_full));
    }

    /// <summary>The picture's width.</summary>
    public int Width => _full.Width;

    /// <summary>The picture's height.</summary>
    public int Height => _full.Height;

    /// <summary>What is painted left and right of the picture.</summary>
    public TileMode Horizontal { get; }

    /// <summary>What is painted above and below the picture.</summary>
    public TileMode Vertical { get; }

    /// <summary>How the picture is read between its pixels.</summary>
    public ImageSampling Sampling { get; }

    /// <summary>A row of the picture, its colours multiplied by their alpha.</summary>
    internal void ReadRow(int y, Span<Vector4> pixels)
    {
        for (int x = 0; x < Width; x++)
            pixels[x] = _full[x, y];
    }

    /// <inheritdoc/>
    public override void Fill(in Matrix3x2D toPaint, int x, int y, Span<Vector4> pixels)
    {
        PointD first = toPaint.Transform(new PointD(x + 0.5, y + 0.5));
        double stepX = toPaint.M11,
            stepY = toPaint.M21;
        if (Sampling == ImageSampling.Nearest)
        {
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] = Nearest(first.X + (stepX * i), first.Y + (stepY * i));
            return;
        }

        // How many of the picture's pixels lie between two pixels of the target, in the direction where they are most.
        double across = (toPaint.M11 * toPaint.M11) + (toPaint.M21 * toPaint.M21),
            down = (toPaint.M12 * toPaint.M12) + (toPaint.M22 * toPaint.M22);
        double level = Math.Log2(Math.Max(across, down)) / 2;
        // A picture turned or moved but not resized must not reach for a smaller copy because of rounding.
        if (!(level > 1e-6))
        {
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] = Linear(_full, first.X + (stepX * i), first.Y + (stepY * i));
            return;
        }

        ImageLevel[] levels = _levels.Value;
        level = Math.Min(level, levels.Length - 1);
        int larger = (int)level;
        float share = (float)(level - larger);
        for (int i = 0; i < pixels.Length; i++)
        {
            double u = first.X + (stepX * i),
                v = first.Y + (stepY * i);
            Vector4 color = Linear(levels[larger], u, v);
            pixels[i] = share > 0 ? Vector4.Lerp(color, Linear(levels[larger + 1], u, v), share) : color;
        }
    }

    private static TileMode Checked(TileMode mode, string name) =>
        mode is >= TileMode.None and <= TileMode.Mirror
            ? mode
            : throw new ArgumentOutOfRangeException(name, mode, "The mode is one of the enumeration's values.");

    private Vector4 Nearest(double u, double v)
    {
        if (!(Math.Abs(u) < Far && Math.Abs(v) < Far))
            return Vector4.Zero;
        int column = Place((int)Math.Floor(u), Width, Horizontal),
            row = Place((int)Math.Floor(v), Height, Vertical);
        return (column | row) < 0 ? Vector4.Zero : _full[column, row];
    }

    private Vector4 Linear(ImageLevel level, double u, double v)
    {
        u = (u * level.Width / Width) - 0.5;
        v = (v * level.Height / Height) - 0.5;
        if (!(Math.Abs(u) < Far && Math.Abs(v) < Far))
            return Vector4.Zero;
        double left = Math.Floor(u),
            top = Math.Floor(v);
        int x0 = Place((int)left, level.Width, Horizontal),
            x1 = Place((int)left + 1, level.Width, Horizontal),
            y0 = Place((int)top, level.Height, Vertical),
            y1 = Place((int)top + 1, level.Height, Vertical);
        float right = (float)(u - left),
            bottom = (float)(v - top);
        return Vector4.Lerp(
            Vector4.Lerp(At(level, x0, y0), At(level, x1, y0), right),
            Vector4.Lerp(At(level, x0, y1), At(level, x1, y1), right),
            bottom
        );
    }

    private static Vector4 At(ImageLevel level, int x, int y) => (x | y) < 0 ? Vector4.Zero : level[x, y];

    // The pixel shown at a place, or -1 for none.
    private static int Place(int at, int size, TileMode mode)
    {
        if ((uint)at < (uint)size)
            return at;
        switch (mode)
        {
            case TileMode.None:
                return -1;
            case TileMode.Clamp:
                return at < 0 ? 0 : size - 1;
            case TileMode.Repeat:
                at %= size;
                return at < 0 ? at + size : at;
            default:
                long period = 2L * size;
                long place = at % period;
                if (place < 0)
                    place += period;
                return (int)(place < size ? place : period - 1 - place);
        }
    }
}
