using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Polygons;

/// <summary>Puts a clip on the skeleton it was made for: <see cref="ClipWay.AsItIs"/>.</summary>
[Experimental("DRMODEL001")]
internal static class ClipAsItIs
{
    // What single precision and the ways of files make of the same rest: a hundredth of a millimetre at a metre, and of a degree.
    private const double SamePlace = 1e-5;
    private const double SameTurn = 0.01;

    // Bones that point otherwise at rest by more than this many degrees are not the same bones, and neither are those that stand
    // farther off than this share of the skeleton's height.
    private const double OtherRest = 1;
    private const double OtherPlace = 0.01;

    /// <summary>Puts it.</summary>
    /// <param name="skin">The bones of the mesh.</param>
    /// <param name="source">Where the clip is from.</param>
    /// <param name="clip">The clip, or the part of it that is taken.</param>
    /// <param name="named">For bones of the mesh those of the clip that are called otherwise.</param>
    /// <param name="notes">Takes what has to be told.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <param name="hold">Is told how many bones get a motion, before memory is taken for one.</param>
    public static PolygonClip Put(
        PolygonSkin skin,
        ClipSource source,
        PolygonClip clip,
        IReadOnlyList<KeyValuePair<string, string>> named,
        List<string>? notes,
        CancellationToken cancellationToken,
        Action<int>? hold = null
    )
    {
        int[] from = Pairs(skin, source.Skin, named);
        bool[] moves = new bool[source.Skin.Bones.Count];
        foreach (PolygonMotion motion in clip.Motions)
            moves[motion.Bone] = true;
        if (!from.Any(bone => bone >= 0))
        {
            string[] theirs = [.. source.Skin.Bones.Select(bone => bone.Name)];
            throw new MalformedFileException(
                $"no bone of the clip has the name of one of the mesh: there are {ModelClips.Some(theirs)}, and here {ModelClips.Some([.. skin.Bones.Select(bone => bone.Name)])}; 'bones' says which is which"
            );
        }

        Tell(skin, source, from, moves, notes);
        DoubleTurn[] own = skin.Turns();
        DoubleTurn[] their = source.Skin.Turns();
        int[] taken = [.. Enumerable.Range(0, from.Length).Where(bone => from[bone] >= 0 && Differs(bone))];
        hold?.Invoke(taken.Length);
        var turns = taken.Select(_ => new Quaternion[clip.Frames]).ToArray();
        var places = taken.Select(_ => new Vector3[clip.Frames]).ToArray();
        var sizes = taken.Select(_ => new Vector3[clip.Frames]).ToArray();
        var frames = new ClipFrames(source.Skin, clip);
        for (int frame = 0; frame < clip.Frames; frame++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            frames.Take(frame);
            for (int i = 0; i < taken.Length; i++)
            {
                int bone = from[taken[i]];
                turns[i][frame] = Quaternion.Normalize(frames.Turns[bone].ToSingle());
                places[i][frame] = frames.Places[bone].ToSingle();
                sizes[i][frame] = frames.Scales[bone].ToSingle();
            }
        }

        // The numbers of the clip itself where there are any, so that not one bit is lost.
        Dictionary<int, PolygonMotion> given = clip.Motions.ToDictionary(motion => motion.Bone);
        return clip with
        {
            Motions =
            [
                .. taken.Select(
                    (bone, i) =>
                        given.TryGetValue(from[bone], out PolygonMotion? motion)
                            ? motion with
                            {
                                Bone = bone,
                            }
                            : new PolygonMotion(bone, turns[i], places[i])
                            {
                                Scales = sizes[i].Any(size => size != Vector3.One) ? sizes[i] : default,
                            }
                ),
            ],
        };

        // Whether the bone would stand elsewhere if it only went along with the one it hangs on here.
        bool Differs(int bone)
        {
            int there = from[bone];
            if (moves[there])
                return true;
            int parent = skin.Bones[bone].Parent;
            if ((parent < 0 ? -1 : from[parent]) != source.Skin.Bones[there].Parent)
                return true;
            (Double3 place, DoubleTurn turn) = skin.OnParent(bone, own);
            (Double3 theirPlace, DoubleTurn theirTurn) = source.Skin.OnParent(there, their);
            return (place - theirPlace).Length() > SamePlace || (turn.Back * theirTurn).Angle > SameTurn;
        }
    }

    /// <summary>For each bone of the mesh the number of the clip's, or -1.</summary>
    private static int[] Pairs(PolygonSkin skin, PolygonSkin source, IReadOnlyList<KeyValuePair<string, string>> named)
    {
        Dictionary<string, int> theirs = source
            .Bones.Index()
            .ToDictionary(one => one.Item.Name, one => one.Index, StringComparer.Ordinal);
        var said = named.ToDictionary(StringComparer.Ordinal);
        foreach ((string ours, string their) in named)
        {
            if (!skin.Bones.Any(bone => bone.Name == ours))
                throw new MalformedFileException($"the mesh has no bone '{ours}'");
            if (!theirs.ContainsKey(their))
                throw new MalformedFileException(
                    $"the clip has no bone '{FileNode.Cut(their)}'; the nearest is '{FileNode.Nearest(their, [.. theirs.Keys])}'"
                );
        }

        return [.. skin.Bones.Select(bone => theirs.GetValueOrDefault(said.GetValueOrDefault(bone.Name, bone.Name), -1))];
    }

    private static void Tell(PolygonSkin skin, ClipSource source, int[] from, bool[] moves, List<string>? notes)
    {
        if (notes is null)
            return;
        var used = from.ToHashSet();
        string[] left =
        [
            .. source.Skin.Bones.Index().Where(one => moves[one.Index] && !used.Contains(one.Index)).Select(one => one.Item.Name),
        ];
        if (left.Length > 0)
            notes.Add(
                $"the clip moves {left.Length} bones that the mesh does not have, which was left out: {ModelClips.Some(left)}"
            );
        TellPlaces(skin, source, from, notes);
        if (!source.IsRestKnown)
            return;
        DoubleTurn[] own = skin.Turns();
        DoubleTurn[] their = source.Skin.Turns();
        (double most, int worst) = (0, 0);
        for (int bone = 0; bone < from.Length; bone++)
        {
            if (from[bone] >= 0 && (own[bone].Back * their[from[bone]]).Angle is var off && off > most)
                (most, worst) = (off, bone);
        }

        if (most > OtherRest)
            notes.Add(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"the bone '{skin.Bones[worst].Name}' of the clip is turned {most:0.#} degrees otherwise at rest than that of the mesh, so what goes with it stands turned by as much"
                )
            );
    }

    /// <summary>
    /// Tells when the clip's figure is of another size, or stands elsewhere: its places are taken as they are. How one stands whose
    /// rest is not known says nothing, but how long its bones are does.
    /// </summary>
    private static void TellPlaces(PolygonSkin skin, ClipSource source, int[] from, List<string> notes)
    {
        (double most, int worst) = (0, 0);
        for (int bone = 0; bone < from.Length; bone++)
        {
            if (from[bone] < 0 || Off(bone) is var off && !(off > most))
                continue;
            (most, worst) = (off, bone);
        }

        if (most > OtherPlace * ClipLoop.Height(skin))
            notes.Add(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"the bone '{skin.Bones[worst].Name}' of the clip stands {most:0.###} m from where that of the mesh does at rest, and the clip's places are taken as they are: for a figure of another size or in another place \"way\" is \"moved\""
                )
            );

        double Off(int bone)
        {
            Vector3 own = skin.Bones[bone].Place;
            Vector3 their = source.Skin.Bones[from[bone]].Place;
            if (source.IsRestKnown)
                return (new Double3(own) - new Double3(their)).Length();
            int parent = skin.Bones[bone].Parent;
            return parent < 0 || from[parent] < 0
                ? 0
                : Math.Abs(
                    (new Double3(own) - new Double3(skin.Bones[parent].Place)).Length()
                        - (new Double3(their) - new Double3(source.Skin.Bones[from[parent]].Place)).Length()
                );
        }
    }
}
