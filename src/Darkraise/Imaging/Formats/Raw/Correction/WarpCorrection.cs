using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;

namespace Darkraise.Imaging.Formats.Raw.Correction;

/// <summary>How the distance from the optical centre in the corrected picture, r, gives the one in the picture before.</summary>
internal enum WarpModel
{
    /// <summary>WarpRectilinear: r times a polynomial of r^2 with four terms.</summary>
    Rectilinear,

    /// <summary>WarpFisheye: a polynomial of the odd powers of arctan r with four terms.</summary>
    Fisheye,

    /// <summary>WarpRectilinear2: r times a polynomial of r with fifteen terms.</summary>
    Radial,

    /// <summary>WarpRectilinear2 with its reciprocal flag: r divided by that polynomial.</summary>
    ReciprocalRadial,
}

/// <summary>One coefficient set of a warp.</summary>
/// <param name="Radial">The polynomial, the lowest power first.</param>
/// <param name="TangentialX">kt0.</param>
/// <param name="TangentialY">kt1.</param>
/// <param name="LeastRadius">The radius below which the polynomial of <see cref="WarpModel.Radial"/> stays.</param>
/// <param name="MostRadius">The radius above which it stays.</param>
internal sealed record WarpSet(
    double[] Radial,
    double TangentialX = 0,
    double TangentialY = 0,
    double LeastRadius = 0,
    double MostRadius = 1
);

/// <summary>WarpRectilinear, WarpFisheye and WarpRectilinear2: takes every sample from its place in the picture before.</summary>
/// <param name="model">What the coefficients mean.</param>
/// <param name="sets">One set for all channels, or one for each.</param>
/// <param name="centerX">The optical centre as a part of the width, 0-1.</param>
/// <param name="centerY">The optical centre as a part of the height, 0-1.</param>
internal sealed class WarpCorrection(WarpModel model, WarpSet[] sets, double centerX, double centerY) : RawCorrection
{
    // The kernel and its 32 phases are those of Adobe's reader, measured on single bright pixels: exact but for the rounding
    // of floats.
    private const int Taps = 4;
    private const int Phases = 32;
    private const int Chunk = 256;

    // One channel of a chromatic correction usually maps to itself. Rounding must not put its places, which are whole
    // numbers, just before the pixel and so one phase off.
    private const double Noise = 1e-9;

    private static readonly float[] s_weights = Weights();

    // A set that maps every point to itself, where the edges must not go through the kernel.
    private bool IsIdentity =>
        model != WarpModel.Fisheye
        && Array.TrueForAll(
            sets,
            set => set is { Radial: [1, ..], TangentialX: 0, TangentialY: 0 } && !set.Radial.AsSpan(1).ContainsAnyExcept(0)
        );

    public override long ExtraBytes(int width, int height, int channels) => (long)width * height * channels * sizeof(ushort);

    /// <summary>The warped picture. One with fewer than five rows or columns has no room for the kernel and stays as it is.</summary>
    public override RawPicture Apply(RawPicture picture, RawDecodeContext context)
    {
        if (IsIdentity || picture.Width <= Taps || picture.Height <= Taps)
            return picture;

        int stride = picture.Width * picture.Channels * sizeof(ushort);
        byte[] samples = CodecBuffers.Rent(checked(stride * picture.Height));
        var warped = new RawPicture(samples, 0, stride, picture.Width, picture.Height, picture.Channels, picture.Mosaic);
        try
        {
            OpticalCenter center = OpticalCenter.Of(centerX, centerY, picture);
            CorrectionRows.Run(
                picture.Height,
                context,
                y =>
                {
                    Span<ushort> row = warped.Row(y);
                    if (sets.Length == 1)
                    {
                        WarpRow(picture, row, y, 0, picture.Channels, sets[0], center);
                        return;
                    }

                    for (int channel = 0; channel < sets.Length; channel++)
                        WarpRow(picture, row, y, channel, 1, sets[channel], center);
                }
            );
        }
        catch
        {
            warped.Dispose();
            throw;
        }

        picture.Dispose();
        return warped;
    }

    private void WarpRow(RawPicture from, Span<ushort> to, int y, int channel, int count, WarpSet set, OpticalCenter center)
    {
        Span<Place> across = stackalloc Place[Chunk];
        Span<Place> down = stackalloc Place[Chunk];
        double dy = (y - center.Y) / center.Farthest;
        for (int start = 0; start < from.Width; start += Chunk)
        {
            int length = Math.Min(Chunk, from.Width - start);
            for (int i = 0; i < length; i++)
            {
                double dx = (start + i - center.X) / center.Farthest;
                double squared = dx * dx + dy * dy;
                double factor = Factor(set, squared);
                double sourceX = factor * dx + set.TangentialX * 2 * dx * dy + set.TangentialY * (squared + 2 * dx * dx);
                double sourceY = factor * dy + set.TangentialY * 2 * dx * dy + set.TangentialX * (squared + 2 * dy * dy);
                across[i] = PlaceAt(center.X + center.Farthest * sourceX, from.Width);
                down[i] = PlaceAt(center.Y + center.Farthest * sourceY, from.Height);
            }

            int at = 0;
            while (at < length)
            {
                int top = down[at].First;
                int end = at + 1;
                while (end < length && down[end].First == top)
                    end++;
                Resample(
                    from,
                    top,
                    across[at..end],
                    down[at..end],
                    to.Slice((start + at) * from.Channels, (end - at) * from.Channels),
                    channel,
                    count
                );
                at = end;
            }
        }
    }

    // Pixels whose kernels start in the same row.
    private static void Resample(
        RawPicture from,
        int top,
        ReadOnlySpan<Place> across,
        ReadOnlySpan<Place> down,
        Span<ushort> to,
        int channel,
        int count
    )
    {
        int step = from.Channels;
        ReadOnlySpan<ushort> row0 = from.Row(top);
        ReadOnlySpan<ushort> row1 = from.Row(top + 1);
        ReadOnlySpan<ushort> row2 = from.Row(top + 2);
        ReadOnlySpan<ushort> row3 = from.Row(top + 3);
        for (int i = 0; i < across.Length; i++)
        {
            ReadOnlySpan<float> x = s_weights.AsSpan(across[i].Phase * Taps, Taps);
            ReadOnlySpan<float> y = s_weights.AsSpan(down[i].Phase * Taps, Taps);
            for (int c = channel; c < channel + count; c++)
            {
                int at = across[i].First * step + c;
                float sum =
                    y[0] * Across(row0, at, step, x)
                    + y[1] * Across(row1, at, step, x)
                    + y[2] * Across(row2, at, step, x)
                    + y[3] * Across(row3, at, step, x);
                to[i * step + c] = CorrectionRows.Clip(sum);
            }
        }
    }

    private static float Across(ReadOnlySpan<ushort> row, int at, int step, ReadOnlySpan<float> x) =>
        x[0] * row[at] + x[1] * row[at + step] + x[2] * row[at + 2 * step] + x[3] * row[at + 3 * step];

    // What the vector from the optical centre is multiplied by.
    private double Factor(WarpSet set, double squared)
    {
        double[] k = set.Radial;
        if (model == WarpModel.Rectilinear)
            return k[0] + squared * (k[1] + squared * (k[2] + squared * k[3]));

        double radius = Math.Sqrt(squared);
        if (model == WarpModel.Fisheye)
        {
            if (radius == 0)
                return k[0];

            double angle = Math.Atan(radius);
            double angle2 = angle * angle;
            return angle * (k[0] + angle2 * (k[1] + angle2 * (k[2] + angle2 * k[3]))) / radius;
        }

        radius = Math.Clamp(radius, set.LeastRadius, set.MostRadius);
        double sum = 0;
        for (int i = k.Length - 1; i >= 0; i--)
            sum = sum * radius + k[i];
        return model == WarpModel.Radial ? sum : 1 / sum;
    }

    // A kernel that does not fit into the picture is replaced by the nearest pixel that has one around it. The comparison is
    // written so that a place that is not a number goes there too.
    private static Place PlaceAt(double position, int size)
    {
        position += Noise;
        double whole = Math.Floor(position);
        if (!(whole >= 1))
            return new Place(0, 0);
        return whole > size - Taps
            ? new Place(size - Taps - 1, 0)
            : new Place((int)whole - 1, (int)((position - whole) * Phases));
    }

    // Cubic convolution with a = -0.75.
    private static float[] Weights()
    {
        var weights = new float[Phases * Taps];
        for (int phase = 0; phase < Phases; phase++)
        {
            for (int tap = 0; tap < Taps; tap++)
            {
                double x = Math.Abs((double)phase / Phases + 1 - tap);
                weights[phase * Taps + tap] = (float)(
                    x < 1 ? (1.25 * x - 2.25) * x * x + 1
                    : x < 2 ? ((-0.75 * x + 3.75) * x - 6) * x + 3
                    : 0
                );
            }
        }

        return weights;
    }

    /// <summary>Where the kernel lies along one axis: its first pixel, and its phase.</summary>
    [StructLayout(LayoutKind.Auto)]
    private readonly record struct Place(int First, int Phase);
}
