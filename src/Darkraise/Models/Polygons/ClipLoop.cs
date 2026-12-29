using System.Diagnostics.CodeAnalysis;
using System.Numerics;

namespace Darkraise.Models.Polygons;

/// <summary>Makes a clip run round.</summary>
[Experimental("DRMODEL001")]
internal static class ClipLoop
{
    // As LoopInspection has them: the same turn in degrees, the same place and what counts as travelling in heights of the figure.
    private const double SameTurn = 0.5;
    private const double SamePlace = 0.001;
    private const double Travels = 0.25;

    /// <summary>
    /// Puts the first pose behind the last unless they are one already. What the clip would have to jump for that, its last step gone
    /// on with, is shared out over its last quarter.
    /// </summary>
    public static PolygonClip Close(PolygonSkin skin, PolygonClip clip, CancellationToken cancellationToken)
    {
        if (clip.Frames < 2)
            return clip;
        var frames = new ClipFrames(skin, clip);
        int count = skin.Bones.Count;
        double height = Height(skin);
        Pose[] first = Of(0);
        Pose[] last = Of(clip.Frames - 1);
        Pose[] before = Of(clip.Frames - 2);

        // One frame more goes as much farther.
        Double3[] way = Ways(skin, frames, clip.Frames - 1, Travels * height);

        if (Enumerable.Range(0, count).All(IsSame))
            return clip;
        int quarter = Math.Max(1, clip.Frames / 4);
        int from = clip.Frames - quarter;
        var gaps = new Pose[count];
        for (int bone = 0; bone < count; bone++)
        {
            (Pose a, Pose b, Pose to) = (before[bone], last[bone], first[bone]);
            Double3 target = to.Place + (way[bone] * (clip.Frames / (clip.Frames - 1.0)));
            DoubleTurn step = b.Turn * a.Turn.Back;
            gaps[bone] = new Pose(
                target - (b.Place + (b.Place - a.Place)),
                to.Turn * (step * b.Turn).Back,
                to.Size - (b.Size + (b.Size - a.Size))
            );
        }

        var made = clip
            .Motions.Select(motion =>
                (
                    motion.Bone,
                    Turns: Longer(motion.Turns),
                    Places: Longer(motion.Places),
                    Scales: motion.Scales.IsEmpty ? null : Longer(motion.Scales)
                )
            )
            .ToArray();
        for (int frame = from; frame <= clip.Frames; frame++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            double share = (frame - from + 1.0) / (quarter + 1);
            share = share * share * (3 - (2 * share));
            bool isEnd = frame == clip.Frames;
            Pose[] here = isEnd ? first : Of(frame);
            foreach (int bone in frames.Order)
            {
                (Double3 place, DoubleTurn turn, Double3 size) = here[bone];
                if (isEnd)
                    place += way[bone] * (clip.Frames / (clip.Frames - 1.0));
                else
                    (place, turn, size) = (
                        place + (gaps[bone].Place * share),
                        gaps[bone].Turn.Part(share) * turn,
                        size + (gaps[bone].Size * share)
                    );
                frames.Put(bone, place, turn, size);
            }

            foreach ((int bone, Quaternion[] turns, Vector3[] places, Vector3[]? scales) in made)
            {
                Quaternion turn = Quaternion.Normalize(frames.Turns[bone].ToSingle());
                turns[frame] = Quaternion.Dot(turns[frame - 1], turn) < 0 ? Quaternion.Negate(turn) : turn;
                places[frame] = frames.Places[bone].ToSingle();
                if (scales is not null)
                    scales[frame] = frames.Scales[bone].ToSingle();
            }
        }

        return clip with
        {
            Frames = clip.Frames + 1,
            Motions = [.. made.Select(one => new PolygonMotion(one.Bone, one.Turns, one.Places) { Scales = one.Scales })],
        };

        bool IsSame(int bone) =>
            (last[bone].Place - way[bone] - first[bone].Place).Length() <= SamePlace * height
            && (last[bone].Size - first[bone].Size).Length() <= SamePlace
            && (last[bone].Turn * first[bone].Turn.Back).Angle <= SameTurn;

        // The size stays the mesh's: only turn and place are told as the bone above sees them.
        Pose[] Of(int frame)
        {
            frames.Take(frame);
            return
            [
                .. Enumerable
                    .Range(0, count)
                    .Select(bone =>
                    {
                        (Double3 place, DoubleTurn turn, _) = frames.OnParent(bone);
                        return new Pose(place, turn, frames.Scales[bone]);
                    }),
            ];
        }

        static T[] Longer<T>(ReadOnlyMemory<T> row)
        {
            var longer = new T[row.Length + 1];
            row.Span.CopyTo(longer);
            return longer;
        }
    }

    /// <summary>
    /// How far each bone carries the figure along the ground from the first frame to the last, as the bone above sees it. One without
    /// a bone above does whatever hangs on it; another only when most of the skeleton goes with it, as with hips below a bone that
    /// stays: a hand that ends elsewhere is no travelling.
    /// </summary>
    private static Double3[] Ways(PolygonSkin skin, ClipFrames frames, int last, double least)
    {
        int count = skin.Bones.Count;
        int[] with = new int[count];
        for (int i = count - 1; i >= 0; i--)
        {
            int bone = frames.Order[i];
            with[bone]++;
            if (skin.Bones[bone].Parent is >= 0 and var above)
                with[above] += with[bone];
        }

        frames.Take(last);
        Double3[] ends = [.. frames.Places];
        frames.Take(0);
        var ways = new Double3[count];
        var gone = new Double3[count];
        foreach (int bone in frames.Order)
        {
            int parent = skin.Bones[bone].Parent;
            if (parent >= 0)
                gone[bone] = gone[parent];
            if (parent >= 0 && 2 * with[bone] <= count)
                continue;
            Double3 own = ends[bone] - frames.Places[bone] - gone[bone];
            own = new Double3(own.X, own.Y, 0);
            if (!(own.Length() > least))
                continue;
            gone[bone] += own;
            // What the bone above is turned and sized by in the first frame, it is in the one behind the last as well.
            ways[bone] = parent < 0 ? own : Below(own, frames.Turns[parent], frames.Scales[parent]);
        }

        return ways;

        static Double3 Below(Double3 way, DoubleTurn turn, Double3 size)
        {
            way = turn.Back.Turned(way);
            return new Double3(Part(way.X, size.X), Part(way.Y, size.Y), Part(way.Z, size.Z));
        }

        static double Part(double way, double size) => size == 0 ? 0 : way / size;
    }

    /// <summary>Whether the last frame is the first again, but for the way that the figure has gone.</summary>
    public static bool IsClosed(PolygonSkin skin, PolygonClip clip, CancellationToken cancellationToken) =>
        clip.Frames > 2 && ReferenceEquals(Close(skin, clip, cancellationToken), clip);

    /// <summary>How high the skeleton is at rest.</summary>
    internal static double Height(PolygonSkin skin) =>
        skin.Bones.Max(bone => (double)bone.Place.Z) - skin.Bones.Min(bone => (double)bone.Place.Z);

    private readonly record struct Pose(Double3 Place, DoubleTurn Turn, Double3 Size);
}
