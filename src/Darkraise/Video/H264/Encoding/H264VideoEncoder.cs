using Darkraise.Video.Encoders;
using Darkraise.Video.Vp9;

namespace Darkraise.Video.H264.Encoding;

/// <summary>Encodes a video of H.264.</summary>
internal sealed class H264VideoEncoder(
    H264StreamWriter stream,
    H264Limits limits,
    int width,
    int height,
    H264SearchDepth depth,
    GroupSettings settings
) : GroupEncoder(width, height, 8, settings, limits.Kept, limits.Group, limits.Reordered)
{
    /// <summary>From how many pictures of one list a picture is made at most.</summary>
    internal const int MostReferences = 3;

    private readonly H264PictureEncoder _encoder = new(stream, limits.Level, depth);
    private readonly List<H264Kept> _dropped = [];
    private readonly H264Kept?[] _kept = new H264Kept?[Places];
    private long _key;
    private int _number;
    private int _keys;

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
        if (isKey)
            (_key, _number, _keys) = (place.Number, 0, _keys + 1);
        long number = place.Number;
        H264Kept[] held = isKey ? [] : [.. _kept.Distinct().Where(one => one is not null).Cast<H264Kept>()];
        H264Kept[] dropped = [.. held.Where(one => IsDropped(one, kept))];
        (int[] first, int[] second) = isKey ? ([], []) : Choose(place);
        var plan = new H264PicturePlan
        {
            Slice = new H264SlicePlan
            {
                Kind =
                    isKey ? H264SliceKind.I
                    : second.Length > 0 ? H264SliceKind.B
                    : H264SliceKind.P,
                IsKey = isKey,
                Key = _keys - 1,
                IsReference = kept != 0,
                Number = _number,
                // Each of both fields of a picture has a number, though they are shown together.
                Order = (int)(2 * (number - _key)),
                References =
                [
                    [.. first.Select(NumberOf)],
                    [.. second.Select(NumberOf)],
                ],
                Kept = [.. held.Select(one => (one.Number, one.Order))],
                Dropped = [.. dropped.Select(one => one.Number)],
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
            Quantizer = (int)Math.Round(6 * Math.Log2(Steps[step] / 8.0 / 0.625)),
        };
        H264SlicePlan slice = plan.Slice;
        if (kept == 0)
        {
            return new PlannedPicture(
                threads =>
                {
                    H264Kept made = _encoder.Take(slice.Number, slice.Order);
                    byte[] data = _encoder.Encode(picture, plan, made, threads);
                    _encoder.Drop(made);
                    return data;
                },
                [.. first, .. second]
            );
        }

        H264Kept own = _encoder.Take(slice.Number, slice.Order);
        _number++;
        H264Kept[] before = [.. _kept.Distinct().Where(one => one is not null).Cast<H264Kept>()];
        for (int i = 0; i < Places; i++)
        {
            if ((kept >> i & 1) != 0)
                _kept[i] = own;
        }

        foreach (H264Kept one in before)
        {
            if (Array.IndexOf(_kept, one) < 0)
                _dropped.Add(one);
        }

        return new PlannedPicture(threads => _encoder.Encode(picture, plan, own, threads), [.. first, .. second]);

        (int, int) NumberOf(int one) => (_kept[one]!.Number, _kept[one]!.Order);
    }

    // Others of the group may still be made from these until all are encoded.
    protected override void EndGroup()
    {
        _dropped.ForEach(_encoder.Drop);
        _dropped.Clear();
    }

    // Whether a picture is in none of the places any more behind the one that is encoded.
    private bool IsDropped(H264Kept one, int kept)
    {
        for (int i = 0; i < Places; i++)
        {
            if (_kept[i] == one && (kept >> i & 1) == 0)
                return false;
        }

        return true;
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
/// <param name="Kept">How many pictures others are made from at once.</param>
/// <param name="Group">How many pictures a group has at most.</param>
/// <param name="Reordered">How many pictures can come before one that is shown before them.</param>
internal sealed record H264Limits(H264Level Level, int Kept, int Group, int Reordered)
{
    /// <summary>Finds them for a video, or gives null when its pictures are too large.</summary>
    internal static H264Limits? Find(int width, int height, double pictures, double bits)
    {
        const int Most = 6,
            NeededFor16 = 5;
        int columns = width + 15 >> 4,
            rows = height + 15 >> 4;
        if (H264Level.Find(columns, rows, pictures, bits) is not { } level)
            return null;
        int kept = Math.Min(level.Held / (columns * rows), Most);
        return kept >= NeededFor16 ? new H264Limits(level, kept, 16, 4) : new H264Limits(level, kept, 8, 3);
    }
}
