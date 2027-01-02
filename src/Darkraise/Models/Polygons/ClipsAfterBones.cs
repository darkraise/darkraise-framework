using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;

namespace Darkraise.Models.Polygons;

/// <summary>What <see cref="BonesStep"/> leaves of the clips: every bone that stays moves as before, whatever it hangs on now.</summary>
[Experimental("DRMODEL001")]
internal static class ClipsAfterBones
{
    // So many points stand for all that a bone carries: the farthest of them in as many directions.
    private const int Directions = 26;

    /// <summary>Makes them.</summary>
    /// <param name="mesh">The mesh before the step.</param>
    /// <param name="skin">Its bones.</param>
    /// <param name="plan">What becomes of them.</param>
    /// <param name="gone">The points that go with dropped bones.</param>
    /// <param name="limits">The limits to hold.</param>
    /// <param name="notes">Takes what has to be told, a line for each clip that loses something.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    public static PolygonClip[] Of(
        PolygonMesh mesh,
        PolygonSkin skin,
        BonePlan plan,
        bool[] gone,
        PolygonLimits limits,
        List<string>? notes,
        CancellationToken cancellationToken
    )
    {
        if (mesh.Clips.Count == 0)
            return [];
        int[] numberOf = new int[skin.Bones.Count];
        int next = 0;
        for (int bone = 0; bone < numberOf.Length; bone++)
            numberOf[bone] = plan.Stays[bone] ? next++ : -1;
        List<(int Point, float Share)>?[] carried = Carried(skin, plan, gone, mesh.Points.Span, cancellationToken);
        var after = new PolygonClip[mesh.Clips.Count];
        long boneFrames = 0;
        for (int i = 0; i < after.Length; i++)
        {
            PolygonClip clip = mesh.Clips[i];
            bool[] moves = new bool[skin.Bones.Count];
            foreach (PolygonMotion motion in clip.Motions)
                moves[motion.Bone] = true;
            // One that went along with a bone it no longer hangs on gets a motion of its own, or it would go another way.
            int[] own = [.. Enumerable.Range(0, moves.Length).Where(bone => plan.Stays[bone] && !moves[bone] && Loses(bone))];
            int[] lost = [.. Enumerable.Range(0, moves.Length).Where(bone => !plan.Stays[bone] && moves[bone])];
            boneFrames += (long)clip.Frames * (clip.Motions.Count - lost.Length + own.Length);
            limits.CheckBoneFrames(boneFrames);
            (PolygonMotion[] made, int worst, double way) = Follow(mesh, skin, plan, clip, own, lost, carried, cancellationToken);
            after[i] = clip with
            {
                Motions =
                [
                    .. clip
                        .Motions.Where(motion => plan.Stays[motion.Bone])
                        .Concat(made)
                        .Select(motion => motion with { Bone = numberOf[motion.Bone] }),
                ],
            };
            if (lost.Length > 0)
                notes?.Add(Told(clip, [.. lost.Select(bone => skin.Bones[bone].Name)], skin.Bones[worst].Name, way));

            bool Loses(int bone)
            {
                // What a bone that stays hung on stays too: with a bone goes all that hangs on it.
                int parent = skin.Bones[bone].Parent;
                return plan.Bones[numberOf[bone]].Parent != (parent < 0 ? -1 : numberOf[parent]);
            }
        }

        return after;
    }

    private static string Told(PolygonClip clip, string[] lost, string worst, double way)
    {
        string bones =
            lost.Length == 1 ? $"the bone {ModelClips.Some(lost)}, which is" : $"the bones {ModelClips.Some(lost)}, which are";
        string points =
            way > 0
                ? string.Create(
                    CultureInfo.InvariantCulture,
                    $"a point that went with '{worst}' stands up to {way:0.######} m from where it stood"
                )
                : "no point that is left went with it";
        return $"the clip '{clip.Name}' moved {bones} gone, and that motion with it: {points}";
    }

    /// <summary>The bones that need a motion now, and how far a point is moved by what is lost.</summary>
    private static (PolygonMotion[] Made, int Worst, double Way) Follow(
        PolygonMesh mesh,
        PolygonSkin skin,
        BonePlan plan,
        PolygonClip clip,
        int[] own,
        int[] lost,
        List<(int Point, float Share)>?[] carried,
        CancellationToken cancellationToken
    )
    {
        var turns = own.Select(_ => new Quaternion[clip.Frames]).ToArray();
        var places = own.Select(_ => new Vector3[clip.Frames]).ToArray();
        var sizes = own.Select(_ => new Vector3[clip.Frames]).ToArray();
        // Those that hang on a lost bone and go too have lost its motion as well.
        int[] astray = [.. Enumerable.Range(0, skin.Bones.Count).Where(bone => carried[bone] is not null)];
        (int worst, double way) = (lost.Length > 0 ? lost[0] : 0, 0);
        if (own.Length == 0 && (lost.Length == 0 || astray.Length == 0))
            return ([], worst, 0);
        var frames = new ClipFrames(skin, clip);
        for (int frame = 0; frame < clip.Frames; frame++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            frames.Take(frame);
            for (int i = 0; i < own.Length; i++)
            {
                turns[i][frame] = Quaternion.Normalize(frames.Turns[own[i]].ToSingle());
                places[i][frame] = frames.Places[own[i]].ToSingle();
                sizes[i][frame] = frames.Scales[own[i]].ToSingle();
            }

            foreach (int bone in astray)
            {
                int heir = Heir(bone);
                foreach ((int point, float share) in carried[bone]!)
                {
                    var rest = new Double3(mesh.Points.Span[point]);
                    Double3 now = heir < 0 ? rest : frames.Moved(heir, rest);
                    double off = share * (frames.Moved(bone, rest) - now).Length();
                    if (off > way)
                        (worst, way) = (bone, off);
                }
            }
        }

        // Rounded to a thousandth of a millimetre, below which is only rounding.
        way = Math.Round(way, 6);
        return (
            [
                .. own.Select(
                    (bone, i) =>
                        new PolygonMotion(bone, turns[i], places[i])
                        {
                            Scales = sizes[i].Any(size => size != Vector3.One) ? sizes[i] : default,
                        }
                ),
            ],
            worst,
            way
        );

        int Heir(int bone)
        {
            while (bone >= 0 && !plan.Stays[bone])
                bone = skin.Bones[bone].Parent;
            return bone;
        }
    }

    /// <summary>For each bone that goes the points that lie farthest out of those it carries and that stay.</summary>
    private static List<(int Point, float Share)>?[] Carried(
        PolygonSkin skin,
        BonePlan plan,
        bool[] gone,
        ReadOnlySpan<Vector3> points,
        CancellationToken cancellationToken
    )
    {
        var farthest = new (int Point, float Share, float Reach)[]?[skin.Bones.Count];
        for (int point = 0; point < gone.Length; point++)
        {
            if ((point & 0xFFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            if (gone[point])
                continue;
            foreach ((int bone, float weight) in PolygonSkin.Of(skin.Weights.Span[point]))
            {
                if (weight <= 0 || plan.Stays[bone])
                    continue;
                (int Point, float Share, float Reach)[] own = farthest[bone] ??= [
                    .. Enumerable.Repeat((-1, 0f, float.NegativeInfinity), Directions),
                ];
                Vector3 beside = points[point] - skin.Bones[bone].Place;
                int direction = 0;
                for (int way = 0; way < 27; way++)
                {
                    if (way == 13)
                        continue;
                    // What little of a point is the bone's moves it as little.
                    float reach =
                        weight
                        * (1e-3f + Vector3.Dot(beside, Vector3.Normalize(new((way % 3) - 1, (way / 3 % 3) - 1, (way / 9) - 1))));
                    if (reach > own[direction].Reach)
                        own[direction] = (point, weight, reach);
                    direction++;
                }
            }
        }

        return [.. farthest.Select(own => own?.Select(one => (one.Point, one.Share)).Distinct().ToList())];
    }
}
