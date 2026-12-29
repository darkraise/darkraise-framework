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
        var way = new Double3[count];
        for (int bone = 0; bone < count; bone++)
        {
            if (skin.Bones[bone].Parent >= 0)
                continue;
            Double3 gone = last[bone].Place - first[bone].Place;
            gone = new Double3(gone.X, gone.Y, 0);
            if (gone.Length() > Travels * height)
                way[bone] = gone;
        }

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

    /// <summary>Whether the last frame is the first again, but for the way that the figure has gone.</summary>
    public static bool IsClosed(PolygonSkin skin, PolygonClip clip, CancellationToken cancellationToken) =>
        clip.Frames > 2 && ReferenceEquals(Close(skin, clip, cancellationToken), clip);

    /// <summary>How high the skeleton is at rest.</summary>
    internal static double Height(PolygonSkin skin) =>
        skin.Bones.Max(bone => (double)bone.Place.Z) - skin.Bones.Min(bone => (double)bone.Place.Z);

    private readonly record struct Pose(Double3 Place, DoubleTurn Turn, Double3 Size);
}
