using Darkraise.Imaging.Codecs.Heic.Hevc;
using Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;
using Darkraise.Imaging.Codecs.Heic.Hevc.Inter;
using Darkraise.Video.Encoders;

namespace Darkraise.Video.Hevc.Encoding;

/// <summary>A picture that others are made from.</summary>
/// <param name="Samples">Its samples.</param>
/// <param name="Picture">The same with its motion.</param>
/// <param name="Plane">Its brightness, in which vectors are sought.</param>
internal sealed record HevcKept(Picture<ushort> Samples, HevcPicture Picture, PaddedPlane Plane);

/// <summary>What a picture is, as whoever plans the pictures of a video says it.</summary>
internal sealed record HevcPicturePlan
{
    /// <summary>What stands before its blocks.</summary>
    internal required HevcSlicePlan Slice { get; init; }

    /// <summary>For both lists the pictures it is made from.</summary>
    internal HevcKept[][] References { get; init; } =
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
}

/// <summary>Encodes the pictures of a video of HEVC, several at once if they do not need one another.</summary>
internal sealed class HevcPictureEncoder(HevcStreamWriter stream, HevcSearchDepth depth)
{
    private readonly Lock _lock = new();
    private readonly PicturePool<ushort> _pool = new(SizesOf(stream.Sequence.Width, stream.Sequence.Height));
    private readonly Stack<HevcMotionField> _motions = new();
    private readonly Stack<PaddedPlane> _planes = new();
    private readonly Stack<HevcPictureWork> _works = new();

    /// <summary>Tells how large the planes of a picture are that is encoded: whole blocks.</summary>
    internal static (int Width, int Height)[] SizesOf(int width, int height)
    {
        (width, height) = (HevcStreamWriter.RoundUp(width), HevcStreamWriter.RoundUp(height));
        return [(width, height), (width / 2, height / 2), (width / 2, height / 2)];
    }

    /// <summary>Gives the place for a picture that is to be made, and what others need of it, until it is dropped.</summary>
    /// <param name="order">Its place among those that are shown.</param>
    internal HevcKept Take(int order)
    {
        HevcSps sequence = stream.Sequence;
        Picture<ushort> samples;
        HevcMotionField? motion;
        PaddedPlane? plane;
        lock (_lock)
        {
            samples = _pool.Take();
            _motions.TryPop(out motion);
            _planes.TryPop(out plane);
        }

        int wide = sequence.Width >> 2;
        motion ??= new HevcMotionField(
            wide,
            wide * (sequence.Height >> 2),
            sequence.Log2CtbSize,
            sequence.PicWidthInCtbs,
            sequence.PicSizeInCtbs
        );
        var picture = new HevcPicture(sequence, samples.Planes[0], samples.Planes[1], samples.Planes[2])
        {
            Motion = motion,
            Order = order,
        };
        return new HevcKept(samples, picture, plane ?? new PaddedPlane(sequence.Width, sequence.Height));
    }

    /// <summary>Encodes a picture.</summary>
    /// <param name="source">What it is to look like; beyond the picture its last samples are repeated.</param>
    /// <param name="plan">What it is.</param>
    /// <param name="made">Where its samples go, and what else others need.</param>
    /// <param name="threads">How many threads work on it.</param>
    internal byte[] Encode(Picture<ushort> source, HevcPicturePlan plan, HevcKept made, int threads)
    {
        HevcPictureWork? work;
        lock (_lock)
            _works.TryPop(out work);
        work ??= new HevcPictureWork(stream, depth);
        byte[] data = work.Encode(source, plan, made, threads);
        lock (_lock)
            _works.Push(work);
        return data;
    }

    /// <summary>Takes back a picture from which no other is made any more.</summary>
    internal void Drop(HevcKept kept)
    {
        lock (_lock)
        {
            kept.Samples.Release();
            _motions.Push(kept.Picture.Motion!);
            _planes.Push(kept.Plane);
        }
    }
}
