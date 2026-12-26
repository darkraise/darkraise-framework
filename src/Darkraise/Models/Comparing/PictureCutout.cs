using System.Diagnostics.CodeAnalysis;
using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Models.Comparing;

/// <summary>
/// Cuts the figure out of a picture. A picture with transparent pixels is taken as it is. Of any other the ground is
/// worked out from its border as a soft gradient, and the figure is the largest thing that stands out from it. An area
/// inside the figure that shows exactly the ground is an opening; one that only comes near it is bright cloth.
/// </summary>
/// <remarks>
/// It reads pictures of one figure in front of an empty, even ground, as model sheets are. What it gets wrong is mended
/// by the <see cref="ReferenceView.Fill"/> and <see cref="ReferenceView.Cut"/> polygons of a view.
/// </remarks>
[Experimental("DRMODEL001")]
public static class PictureCutout
{
    // The levels (of 255) by which a pixel has to differ from the ground, measured on JPEG pictures of model sheets.
    private const float StandsOut = 7.5f;
    private const float SurelyGround = 4;
    private const float MaybeGround = 8;

    // An opening shows the ground itself; cloth as bright as the ground still differs by more than this on average.
    private const double ExactlyGround = 2.2;

    /// <summary>Tells which pixels of <paramref name="picture"/> are the figure.</summary>
    /// <param name="picture">The picture, a <see cref="PixelFormat.Rgba8"/> buffer.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The figure.</returns>
    /// <exception cref="ArgumentException">The buffer has another format.</exception>
    /// <exception cref="MalformedFileException">The picture is empty, or its ground is not even enough to tell the figure from it.</exception>
    public static PictureMask Cut(PixelBuffer picture, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(picture);
        if (picture.Format != PixelFormat.Rgba8)
            throw new ArgumentException($"The picture is {picture.Format}, expected is Rgba8.", nameof(picture));
        cancellationToken.ThrowIfCancellationRequested();
        var mask = new PictureMask(picture.Width, picture.Height);
        if (!TakeTransparency(picture, mask))
            TakeFromGround(picture, mask, cancellationToken);
        return mask;
    }

    private static bool TakeTransparency(PixelBuffer picture, PictureMask mask)
    {
        long clear = 0;
        for (int y = 0; y < picture.Height; y++)
        {
            ReadOnlySpan<byte> row = picture.GetRow(0, y);
            Span<byte> cells = mask.Cells.AsSpan(y * mask.Width, mask.Width);
            for (int x = 0; x < cells.Length; x++)
            {
                bool solid = row[(x * 4) + 3] > 127;
                cells[x] = solid ? (byte)1 : (byte)0;
                clear += solid ? 0 : 1;
            }
        }

        if (clear == mask.Cells.Length)
            throw new MalformedFileException("the picture is wholly transparent");
        return clear > mask.Cells.Length / 1000;
    }

    private static void TakeFromGround(PixelBuffer picture, PictureMask mask, CancellationToken cancellationToken)
    {
        int width = mask.Width;
        int height = mask.Height;
        byte[] cells = mask.Cells;
        float[] difference = DifferenceFromGround(picture, cancellationToken);
        for (int i = 0; i < cells.Length; i++)
            cells[i] = difference[i] > StandsOut ? (byte)1 : (byte)0;

        // Close small tears, then drop what is one pixel wide.
        PictureMask.Spread(cells, width, height, 1, 2, cancellationToken);
        PictureMask.Spread(cells, width, height, 0, 2, cancellationToken);
        PictureMask.Spread(cells, width, height, 0, 1, cancellationToken);
        PictureMask.Spread(cells, width, height, 1, 1, cancellationToken);
        KeepLargest(cells, width, height, cancellationToken);
        FillCloth(cells, width, height, difference, cancellationToken);
        TrimEdge(cells, width, height, difference, cancellationToken);
    }

    /// <summary>
    /// Takes the soft rim off: smoothing lets the figure stand out a dot or two beyond its edge, which lies where the
    /// difference has fallen to half of what it is just inside.
    /// </summary>
    private static void TrimEdge(byte[] cells, int width, int height, float[] difference, CancellationToken cancellationToken)
    {
        const int Rim = 2;
        for (int step = 0; step < Rim; step++)
        {
            byte[] before = [.. cells];
            for (int y = 0; y < height; y++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                for (int x = 0; x < width; x++)
                {
                    int at = (y * width) + x;
                    bool edge =
                        before[at] != 0
                        && (
                            (x > 0 && before[at - 1] == 0)
                            || (x + 1 < width && before[at + 1] == 0)
                            || (y > 0 && before[at - width] == 0)
                            || (y + 1 < height && before[at + width] == 0)
                        );
                    if (!edge)
                        continue;
                    float peak = 0;
                    for (int j = Math.Max(0, y - Rim); j <= Math.Min(height - 1, y + Rim); j++)
                    for (int i = Math.Max(0, x - Rim); i <= Math.Min(width - 1, x + Rim); i++)
                        if (before[(j * width) + i] != 0)
                            peak = MathF.Max(peak, difference[(j * width) + i]);
                    if (difference[at] < peak / 2)
                        cells[at] = 0;
                }
            }
        }
    }

    private static void KeepLargest(byte[] cells, int width, int height, CancellationToken cancellationToken)
    {
        (int[] labels, int count) = PictureMask.Areas(cells, width, height, 1, cancellationToken);
        if (count == 0)
            throw new MalformedFileException("no figure stands out from the ground of the picture");
        var sizes = new long[count + 1];
        foreach (int label in labels)
            sizes[label]++;
        sizes[0] = 0;
        int largest = sizes.IndexOf(sizes.Max());
        for (int i = 0; i < cells.Length; i++)
            cells[i] = labels[i] == largest ? (byte)1 : (byte)0;
    }

    /// <summary>Fills every hole of the figure that is not a real opening.</summary>
    private static void FillCloth(byte[] cells, int width, int height, float[] difference, CancellationToken cancellationToken)
    {
        (int[] labels, int count) = PictureMask.Areas(cells, width, height, 0, cancellationToken);
        byte[] inner = [.. cells];
        PictureMask.Spread(inner, width, height, 1, 3, cancellationToken);
        var sizes = new long[count + 1];
        var innerSizes = new long[count + 1];
        var sums = new double[count + 1];
        var outside = new bool[count + 1];
        for (int i = 0; i < cells.Length; i++)
        {
            int label = labels[i];
            int x = i % width;
            sizes[label]++;
            if (x == 0 || x == width - 1 || i < width || i >= cells.Length - width)
                outside[label] = true;
            if (inner[i] != 0)
                continue;
            innerSizes[label]++;
            sums[label] += difference[i];
        }

        double least = Math.Max(20, cells.Length * 0.00035);
        for (int i = 0; i < cells.Length; i++)
        {
            int label = labels[i];
            if (label == 0 || outside[label])
                continue;
            bool opening = sizes[label] > least && innerSizes[label] > 0 && sums[label] / innerSizes[label] < ExactlyGround;
            if (!opening)
                cells[i] = 1;
        }
    }

    /// <summary>
    /// Per pixel, how far its smoothed colour lies from the ground's at that place, the largest of the three channels.
    /// The ground is a gradient of second degree through the border, then through all that agrees with it.
    /// </summary>
    private static float[] DifferenceFromGround(PixelBuffer picture, CancellationToken cancellationToken)
    {
        int width = picture.Width;
        int height = picture.Height;
        int rows = Math.Max(2, height / 48);
        int columns = Math.Max(2, width / 54);
        var ground = new byte[width * height];
        long border = 0;
        for (int i = 0; i < ground.Length; i++)
        {
            ground[i] = OnBorder(i) ? (byte)1 : (byte)0;
            border += ground[i];
        }

        var difference = new float[ground.Length];
        var smoothed = new float[ground.Length];
        Span<double> gradient = stackalloc double[3 * Gradient.Terms];
        for (int round = 0; ; round++)
        {
            Gradient.Fit(picture, ground, gradient, cancellationToken);
            Array.Clear(difference);
            for (int channel = 0; channel < 3; channel++)
                AddChannel(
                    picture,
                    channel,
                    gradient.Slice(channel * Gradient.Terms, Gradient.Terms),
                    smoothed,
                    difference,
                    cancellationToken
                );
            if (round == 3)
                break;

            for (int i = 0; i < ground.Length; i++)
                ground[i] = difference[i] < SurelyGround ? (byte)1 : (byte)0;
            PictureMask.Spread(ground, width, height, 0, 3, cancellationToken);
            for (int i = 0; i < ground.Length; i++)
                if (difference[i] < MaybeGround && OnBorder(i))
                    ground[i] = 1;
        }

        long agrees = 0;
        for (int i = 0; i < ground.Length; i++)
            if (difference[i] < MaybeGround && OnBorder(i))
                agrees++;
        if (agrees * 2 < border)
            throw new MalformedFileException(
                "the ground round the figure is not even, so the figure cannot be told from it; give a picture with an even or a transparent ground"
            );
        return difference;

        bool OnBorder(int i)
        {
            int x = i % width;
            int y = i / width;
            return x < columns || x >= width - columns || y < rows || y >= height - rows;
        }
    }

    /// <summary>Smooths one channel's distance from the ground (a Gaussian of one pixel) and keeps the larger absolute value.</summary>
    private static void AddChannel(
        PixelBuffer picture,
        int channel,
        ReadOnlySpan<double> gradient,
        float[] smoothed,
        float[] difference,
        CancellationToken cancellationToken
    )
    {
        const int Radius = 4;
        ReadOnlySpan<float> weights = [0.39894347f, 0.24197145f, 0.05399113f, 0.00443186f, 0.00013383f];
        int width = picture.Width;
        int height = picture.Height;
        var line = new float[width + (2 * Radius)];
        for (int y = 0; y < height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReadOnlySpan<byte> pixels = picture.GetRow(0, y);
            for (int x = 0; x < width; x++)
                line[x + Radius] = pixels[(x * 4) + channel] - (float)Gradient.At(gradient, x, y, width, height);
            for (int x = 1; x <= Radius; x++)
            {
                line[Radius - x] = line[Radius + Mirrored(-x, width)];
                line[Radius + width - 1 + x] = line[Radius + Mirrored(width - 1 + x, width)];
            }

            Span<float> into = smoothed.AsSpan(y * width, width);
            for (int x = 0; x < width; x++)
            {
                float sum = line[x + Radius] * weights[0];
                for (int k = 1; k <= Radius; k++)
                    sum += (line[x + Radius - k] + line[x + Radius + k]) * weights[k];
                into[x] = sum;
            }
        }

        for (int y = 0; y < height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Span<float> into = line.AsSpan(0, width);
            ReadOnlySpan<float> middle = smoothed.AsSpan(y * width, width);
            for (int x = 0; x < width; x++)
                into[x] = middle[x] * weights[0];
            for (int k = 1; k <= Radius; k++)
            {
                ReadOnlySpan<float> above = smoothed.AsSpan(Mirrored(y - k, height) * width, width);
                ReadOnlySpan<float> below = smoothed.AsSpan(Mirrored(y + k, height) * width, width);
                for (int x = 0; x < width; x++)
                    into[x] += (above[x] + below[x]) * weights[k];
            }

            Span<float> result = difference.AsSpan(y * width, width);
            for (int x = 0; x < width; x++)
                result[x] = MathF.Max(result[x], MathF.Abs(into[x]));
        }
    }

    /// <summary>The index mirrored at both ends of a line, as in <c>b a | a b c | c b</c>.</summary>
    private static int Mirrored(int index, int length)
    {
        index = index < 0 ? -index - 1 : index;
        index %= 2 * length;
        return index < length ? index : (2 * length) - 1 - index;
    }

    /// <summary>A colour that changes softly over the picture: c0 + c1·x + c2·y + c3·x² + c4·y² + c5·x·y.</summary>
    private static class Gradient
    {
        public const int Terms = 6;

        public static double At(ReadOnlySpan<double> c, int column, int row, int width, int height)
        {
            double x = ((double)column / width) - 0.5;
            double y = ((double)row / height) - 0.5;
            return c[0] + (x * (c[1] + (c[3] * x) + (c[5] * y))) + (y * (c[2] + (c[4] * y)));
        }

        /// <summary>The three channels' gradients nearest to the pixels of <paramref name="ground"/> (least squares).</summary>
        public static void Fit(PixelBuffer picture, byte[] ground, Span<double> result, CancellationToken cancellationToken)
        {
            int width = picture.Width;
            int height = picture.Height;
            var sums = new double[Terms, Terms + 3];
            Span<double> term = stackalloc double[Terms];
            for (int row = 0; row < height; row++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ReadOnlySpan<byte> pixels = picture.GetRow(0, row);
                double y = ((double)row / height) - 0.5;
                for (int column = 0; column < width; column++)
                {
                    if (ground[(row * width) + column] == 0)
                        continue;
                    double x = ((double)column / width) - 0.5;
                    (term[0], term[1], term[2], term[3], term[4], term[5]) = (1, x, y, x * x, y * y, x * y);
                    for (int i = 0; i < Terms; i++)
                    {
                        for (int j = i; j < Terms; j++)
                            sums[i, j] += term[i] * term[j];
                        for (int c = 0; c < 3; c++)
                            sums[i, Terms + c] += term[i] * pixels[(column * 4) + c];
                    }
                }
            }

            for (int i = 0; i < Terms; i++)
            for (int j = 0; j < i; j++)
                sums[i, j] = sums[j, i];
            Solve(sums, result);
        }

        /// <summary>Elimination with the largest pivot; a term the pixels say nothing about becomes 0.</summary>
        private static void Solve(double[,] sums, Span<double> result)
        {
            double tiny = Math.Max(sums[0, 0], 1) * 1e-10;
            Span<int> pivotOf = stackalloc int[Terms];
            int used = 0;
            for (int column = 0; column < Terms; column++)
            {
                int pivot = used;
                for (int row = used + 1; row < Terms; row++)
                    if (Math.Abs(sums[row, column]) > Math.Abs(sums[pivot, column]))
                        pivot = row;
                if (Math.Abs(sums[pivot, column]) <= tiny)
                {
                    pivotOf[column] = -1;
                    continue;
                }

                for (int k = 0; k < Terms + 3; k++)
                    (sums[used, k], sums[pivot, k]) = (sums[pivot, k], sums[used, k]);
                for (int row = 0; row < Terms; row++)
                {
                    if (row == used)
                        continue;
                    double factor = sums[row, column] / sums[used, column];
                    for (int k = column; k < Terms + 3; k++)
                        sums[row, k] -= factor * sums[used, k];
                }

                pivotOf[column] = used++;
            }

            for (int c = 0; c < 3; c++)
            for (int column = 0; column < Terms; column++)
                result[(c * Terms) + column] =
                    pivotOf[column] < 0 ? 0 : sums[pivotOf[column], Terms + c] / sums[pivotOf[column], column];
        }
    }
}
