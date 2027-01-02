using Darkraise.Video.Encoders;

namespace Darkraise.Video.H264.Encoding;

/// <summary>A picture that others are made from.</summary>
internal sealed record H264Kept(H264Frame Frame, H264Halves Halves, int Number, int Order);

/// <summary>What a picture is, as whoever plans the pictures of a video says it.</summary>
internal sealed record H264PicturePlan
{
    /// <summary>What stands before its macroblocks; the quantizer is found from the rest.</summary>
    internal required H264SlicePlan Slice { get; init; }

    /// <summary>For both lists the pictures it is made from.</summary>
    internal H264Kept[][] References { get; init; } =
    [
        [],
        [],
    ];

    /// <summary>For both lists the vectors into each that were found before.</summary>
    internal Vector[]?[][] Guesses { get; init; } =
    [
        [],
        [],
    ];

    /// <summary>Its quantizer.</summary>
    internal required int Quantizer { get; init; }
}

/// <summary>Encodes the pictures of a video of H.264, several at once if they do not need one another.</summary>
internal sealed class H264PictureEncoder(H264StreamWriter stream, H264Level level, H264SearchDepth depth)
{
    private readonly Lock _lock = new();
    private readonly PicturePool<ushort> _pool = new(SizesOf(16 * stream.Columns, 16 * stream.Rows));
    private readonly Stack<H264Motion> _motions = new();
    private readonly Stack<H264Halves> _halves = new();
    private readonly Stack<H264PictureWork> _works = new();
    private int _count;

    /// <summary>Tells how large the planes of a picture are that is encoded: whole macroblocks.</summary>
    internal static (int Width, int Height)[] SizesOf(int width, int height)
    {
        (width, height) = (width + 15 & ~15, height + 15 & ~15);
        return [(width, height), (width / 2, height / 2), (width / 2, height / 2)];
    }

    /// <summary>Gives the place for a picture that is to be made, and what others need of it, until it is dropped.</summary>
    /// <param name="number">Its number among those that others are made from.</param>
    /// <param name="order">When it is shown.</param>
    internal H264Kept Take(int number, int order)
    {
        Picture<ushort> samples;
        H264Motion? motion;
        H264Halves? halves;
        int id;
        lock (_lock)
        {
            samples = _pool.Take();
            _motions.TryPop(out motion);
            _halves.TryPop(out halves);
            id = _count++;
        }

        var frame = new H264Frame(id, samples, motion ?? new H264Motion(stream.Columns * stream.Rows))
        {
            Coded = H264Frame.Both,
            ShortTerm = H264Frame.Both,
            Number = number,
        };
        frame.SetOrders(H264Frame.Both, order, order);
        return new H264Kept(frame, halves ?? new H264Halves(16 * stream.Columns, 16 * stream.Rows), number, order);
    }

    /// <summary>Encodes a picture.</summary>
    /// <param name="source">What it is to look like; beyond the picture its last samples are repeated.</param>
    /// <param name="plan">What it is.</param>
    /// <param name="made">Where its samples go, and what else others need.</param>
    /// <param name="threads">How many threads work on it.</param>
    internal byte[] Encode(Picture<ushort> source, H264PicturePlan plan, H264Kept made, int threads)
    {
        H264PictureWork? work;
        lock (_lock)
            _works.TryPop(out work);
        work ??= new H264PictureWork(stream, level, depth);
        byte[] data = work.Encode(source, plan, made, threads);
        lock (_lock)
            _works.Push(work);
        return data;
    }

    /// <summary>Takes back a picture from which no other is made any more.</summary>
    internal void Drop(H264Kept kept)
    {
        lock (_lock)
        {
            kept.Frame.Samples!.Release();
            _motions.Push(kept.Frame.Motion);
            _halves.Push(kept.Halves);
        }
    }
}
