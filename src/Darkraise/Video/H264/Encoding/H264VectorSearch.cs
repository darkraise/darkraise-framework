using Darkraise.Video.Encoders;
using Darkraise.Video.Vp9;

namespace Darkraise.Video.H264.Encoding;

/// <summary>The brightness of a picture, with the samples that lie halfway between others.</summary>
internal sealed class H264Halves
{
    // Vectors lead no further beyond a picture, with the block and the sample behind it.
    private const int Around = 80,
        Side = 16;

    internal H264Halves(int width, int height) =>
        Planes = [.. Enumerable.Range(0, 4).Select(_ => new PaddedPlane(width, height))];

    /// <summary>The samples themselves, those halfway to the right, those halfway down, and those between four.</summary>
    internal PaddedPlane[] Planes { get; }

    internal PaddedPlane Whole => Planes[0];

    internal void Make(ReadOnlySpan<ushort> samples, int stride, int threads)
    {
        Whole.CopyFrom(samples, stride);
        int height = Whole.Height,
            width = Whole.Width,
            from = -Around / Side,
            to = (height + Around + Side - 1) / Side;
        Parallel.For(
            from,
            to,
            new ParallelOptions { MaxDegreeOfParallelism = threads },
            () => new ushort[H264Interpolation.BlockStride * (Side + 1)],
            (row, _, block) =>
            {
                for (int x = -Around; x < width + Around; x += Side)
                {
                    for (int kind = 1; kind < 4; kind++)
                    {
                        H264Interpolation.TakeBrightness(
                            Whole.Samples,
                            Whole.PlaceOf(x, row * Side),
                            Whole.Stride,
                            block,
                            Side,
                            Side,
                            2 * (kind & 1),
                            2 * (kind >> 1),
                            255
                        );
                        PaddedPlane plane = Planes[kind];
                        for (int y = 0; y < Side; y++)
                            block
                                .AsSpan(y * H264Interpolation.BlockStride, Side)
                                .CopyTo(plane.Samples.AsSpan(plane.PlaceOf(x, row * Side + y)));
                    }
                }

                return block;
            },
            _ => { }
        );
    }
}

/// <summary>What the vectors of a picture cost.</summary>
internal sealed class H264VectorCosts
{
    private const int Most = 1 << 14;

    // By whether the vectors beside it differed little, more, or much from what was expected: across, and down.
    private readonly ushort[][] _costs = new ushort[6][];

    internal H264VectorCosts(byte[] contexts)
    {
        ReadOnlySpan<int> beside = [0, 10, 40];
        for (int i = 0; i < _costs.Length; i++)
        {
            _costs[i] = new ushort[Most];
            for (int value = 0; value < Most; value++)
            {
                var costs = new H264SymbolCosts(contexts);
                H264BlockCoder.CodeDifference(ref costs, i < 3 ? 40 : 47, beside[i % 3], value);
                _costs[i][value] = (ushort)Math.Min(costs.Sum, ushort.MaxValue);
            }
        }
    }

    /// <summary>Tells what a difference costs, in quarters of a pixel.</summary>
    /// <param name="across">How much it is across.</param>
    /// <param name="down">How much it is down.</param>
    /// <param name="besideAcross">How much those beside it differ across: 0, 1 or 2.</param>
    /// <param name="besideDown">The same down.</param>
    internal int Of(int across, int down, int besideAcross, int besideDown) =>
        _costs[besideAcross][Math.Min(Math.Abs(across), Most - 1)] + _costs[3 + besideDown][Math.Min(Math.Abs(down), Most - 1)];

    internal static int KindOf(int beside) =>
        beside < 3 ? 0
        : beside > 32 ? 2
        : 1;
}

/// <summary>Finds vectors as H.264 has them: in quarters of a pixel, which are the mean of two that are halves or whole.</summary>
/// <remarks>As for the other codecs vectors count eighths.</remarks>
internal sealed class H264VectorSearch(H264VectorCosts costs) : VectorSearch
{
    // For the quarters across, and four times those down, from which planes the two samples come, and whether they lie one further to
    // the right or below: the plane, 4 for the right and 8 for below.
    private static ReadOnlySpan<byte> First => [0, 0, 1, 1, 0, 1, 1, 1, 2, 2, 3, 3, 2, 9, 9, 9];

    private static ReadOnlySpan<byte> Second => [0, 1, 1, 4, 2, 2, 3, 6, 2, 3, 3, 6, 8, 2, 3, 6];

    private readonly ushort[] _own = new ushort[17 * Stride];

    /// <summary>The picture in which a vector is sought.</summary>
    internal H264Halves Halves { get; set; } = null!;

    /// <summary>How much the vectors beside the block differ from what was expected: across, and down.</summary>
    internal (int Across, int Down) Beside { get; set; }

    /// <inheritdoc/>
    internal override void Make(PaddedPlane plane, Vector vector, int filter, ushort[] to, bool isSecond)
    {
        int part = (vector.Y >> 1 & 3) * 4 + (vector.X >> 1 & 3),
            at = plane.PlaceOf(X + (vector.X >> 3), Y + (vector.Y >> 3));
        bool isMean = First[part] != Second[part];
        ushort[] target = isMean && isSecond ? _own : to;
        Copy(First[part], target, isSecond && !isMean);
        if (!isMean)
            return;
        Copy(Second[part], target, true);
        if (isSecond)
            Vp9Motion.Copy(_own, Stride, to, Stride, Width, Height, true);

        void Copy(int from, ushort[] target, bool isMixed)
        {
            PaddedPlane own = Halves.Planes[from & 3];
            int begin = at + (from >> 2 & 1) + (from >> 3) * own.Stride;
            Vp9Motion.Copy(own.Samples.AsSpan(begin), own.Stride, target, Stride, Width, Height, isMixed);
        }
    }

    /// <summary>Tells what a vector costs that is expected near another.</summary>
    internal int BitsOf(Vector vector, Vector near) => CostOf(vector.Y - near.Y, vector.X - near.X, false);

    protected override int CostOf(int down, int across, bool isFine) =>
        costs.Of(across >> 1, down >> 1, Beside.Across, Beside.Down);
}
