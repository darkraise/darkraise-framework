using Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;
using Darkraise.Video.Encoders;
using Darkraise.Video.Vp9;

namespace Darkraise.Video.Hevc.Encoding;

/// <summary>Encodes a video of HEVC.</summary>
internal sealed class HevcVideoEncoder(
    HevcStreamWriter stream,
    HevcLimits limits,
    int width,
    int height,
    int bits,
    HevcSearchDepth depth,
    GroupSettings settings
) : GroupEncoder(width, height, bits, settings, limits.Kept, limits.Group, limits.Reordered)
{
    /// <summary>From how many pictures of one list a picture is made at most.</summary>
    internal const int MostReferences = 3;

    private const int Coarsest = 51;

    private readonly HevcPictureEncoder _encoder = new(stream, depth);
    private readonly List<HevcKept> _dropped = [];
    private readonly HevcKept?[] _kept = new HevcKept?[Places];
    private long _key;

    // Those of VP9, so that a step and a quality mean the same.
    protected override ReadOnlySpan<short> Steps => Vp9Tables.Ac8;

    protected override PlannedPicture Plan(
        Picture<ushort> picture,
        GroupPicture place,
        PictureAnalysis analysis,
        int kept,
        int step
    )
    {
        bool isKey = place.Before == Nothing;
        long number = place.Number;
        if (isKey)
            _key = number;
        int order = (int)(number - _key);
        HevcKept[] before = [.. _kept.Distinct().OfType<HevcKept>()];
        (int[] first, int[] second) = isKey ? ([], []) : Choose(place);
        var plan = new HevcPicturePlan
        {
            Slice = new HevcSlicePlan
            {
                Kind =
                    isKey ? HevcSliceHeader.TypeI
                    : second.Length > 0 ? HevcSliceHeader.TypeB
                    : HevcSliceHeader.TypeP,
                IsKey = isKey,
                IsReference = kept != 0,
                Order = order,
                Held = isKey ? [] : [.. before.Select(one => one.Picture.Order - order)],
                References =
                [
                    [.. first.Select(DistanceOf)],
                    [.. second.Select(DistanceOf)],
                ],
                Collocated =
                    isKey ? null
                    : second.Length > 0 ? (1, 0)
                    : (0, 0),
                Quantizer = Math.Min((int)Math.Round(6 * Math.Log2(Steps[step] / 8.0 / 0.625)), Coarsest),
            },
            References =
            [
                [.. first.Select(one => _kept[one]!)],
                [.. second.Select(one => _kept[one]!)],
            ],
            Guesses =
            [
                [.. first.Select(one => GuessesFor(one, place, analysis))],
                [.. second.Select(one => GuessesFor(one, place, analysis))],
            ],
        };
        if (kept == 0)
        {
            return new PlannedPicture(
                threads =>
                {
                    HevcKept made = _encoder.Take(order);
                    byte[] data = _encoder.Encode(picture, plan, made, threads);
                    _encoder.Drop(made);
                    return data;
                },
                [.. first, .. second]
            );
        }

        HevcKept own = _encoder.Take(order);
        for (int i = 0; i < Places; i++)
        {
            if ((kept >> i & 1) != 0)
                _kept[i] = own;
        }

        foreach (HevcKept one in before)
        {
            if (Array.IndexOf(_kept, one) < 0)
                _dropped.Add(one);
        }

        return new PlannedPicture(threads => _encoder.Encode(picture, plan, own, threads), [.. first, .. second]);

        int DistanceOf(int one) => _kept[one]!.Picture.Order - order;
    }

    // Others of the group may still be made from these until all are encoded.
    protected override void EndGroup()
    {
        _dropped.ForEach(_encoder.Drop);
        _dropped.Clear();
    }

    // Finds the pictures for both lists: the nearest before it and behind it, and the best of the others.
    private (int[] First, int[] Second) Choose(GroupPicture picture)
    {
        long number = picture.Number;
        int past = Nearest(number, false),
            future = Nearest(number, true);
        var first = new List<int> { past };
        var others = Enumerable
            .Range(0, Places)
            .Where(place =>
                KeptIn(place) != Nothing && IsReady(place, picture) && (future < 0 || KeptIn(place) != KeptIn(future))
            )
            .OrderBy(place => Math.Abs(KeptIn(place) - number) * (1 + LayerIn(place)));
        foreach (int place in others)
        {
            if (first.Count <= depth.Others && first.TrueForAll(one => KeptIn(one) != KeptIn(place)))
                first.Add(place);
        }

        return ([.. first], future < 0 ? [] : [future]);
    }
}

/// <summary>What a video may ask of a player.</summary>
/// <param name="Level">Its level.</param>
/// <param name="IsHigh">Whether it takes the High tier.</param>
/// <param name="Kept">How many pictures others are made from at once.</param>
/// <param name="Group">How many pictures a group has at most.</param>
/// <param name="Reordered">How many pictures can come before one that is shown before them.</param>
internal sealed record HevcLimits(HevcVideoLevel Level, bool IsHigh, int Kept, int Group, int Reordered)
{
    /// <summary>Finds them for a video, or gives null when its pictures are too large.</summary>
    internal static HevcLimits? Find(int width, int height, double pictures, double bits)
    {
        const int Most = 6;
        (width, height) = (HevcStreamWriter.RoundUp(width), HevcStreamWriter.RoundUp(height));
        if (HevcVideoLevel.Find(width, height, pictures, bits, out bool isHigh) is not { } level)
            return null;
        // One of those that a player holds is the picture that it decodes.
        return new HevcLimits(level, isHigh, Math.Min(level.HeldOf(width, height) - 1, Most), 16, 4);
    }
}
