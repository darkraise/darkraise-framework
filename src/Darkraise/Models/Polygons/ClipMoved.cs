using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Polygons;

/// <summary>
/// Moves a clip to the skeleton of another figure: <see cref="ClipWay.Moved"/>. Both are first turned to look the same way. Then
/// each limb points where that of the clip does and is rolled about its length as that is from its rest; the trunk leans and twists
/// alike, however many bones each has in it; and the hips go the same way in leg lengths.
/// </summary>
[Experimental("DRMODEL001")]
internal sealed class ClipMoved
{
    private const double Nothing = 1e-9;

    // A bone that turns by fewer degrees than this, or goes by less than this share of the skeleton's height, stands still.
    private const double Still = 1;
    private const double StillPlace = 0.005;

    // What each part of a limb points to.
    private static readonly (string Part, string Next)[] s_limbs =
    [
        (FigureBones.Arm, FigureBones.ForeArm),
        (FigureBones.ForeArm, FigureBones.Hand),
        (FigureBones.Hand, FigureBones.Hand + "Middle1"),
        (FigureBones.UpLeg, FigureBones.Leg),
        (FigureBones.Leg, FigureBones.Foot),
        (FigureBones.Foot, FigureBones.Toe),
        .. FigureBones.Fingers.SelectMany(finger =>
            Enumerable
                .Range(1, 2)
                .Select(joint => ($"{FigureBones.Hand}{finger}{joint}", $"{FigureBones.Hand}{finger}{joint + 1}"))
        ),
    ];

    private readonly PolygonSkin _skin;
    private readonly PolygonSkin _source;
    private readonly FigureBones _ours;
    private readonly FigureBones _theirs;
    private readonly DoubleTurn[] _own;
    private readonly DoubleTurn[] _their;
    private readonly DoubleTurn _facing;
    private readonly double _size;
    private readonly string _top;
    private readonly double _ownTwist;
    private readonly double _theirTwist;

    // For each bone of the mesh the one of the clip, or -1; what lays its rest along that one's; and the bones both point to.
    private readonly int[] _from;
    private readonly DoubleTurn[] _along;
    private readonly (int Ours, int Theirs)[] _next;

    private ClipMoved(PolygonSkin skin, ClipSource source, IReadOnlyList<KeyValuePair<string, string>> named, List<string>? notes)
    {
        (_skin, _source) = (skin, source.Skin);
        (_own, _their) = (skin.Turns(), source.Skin.Turns());
        (_ours, _theirs, List<(int, int)> others) = Known(skin, source.Skin, named, notes);
        if (!source.IsRestKnown)
            notes?.Add(
                "the clip's file holds a skeleton without a figure; how its bones lie there is taken for how it stands at rest"
            );
        double legs = _theirs.LegOf(source.Skin);
        if (legs < Nothing || _ours.LegOf(skin) < Nothing)
            throw new MalformedFileException("the legs have no length, by which the way of the hips is told");
        _size = _ours.LegOf(skin) / legs;
        _facing = DoubleTurn.About('z', Across(skin, _ours) - Across(source.Skin, _theirs));
        _top = _ours[FigureBones.Neck] >= 0 && _theirs[FigureBones.Neck] >= 0 ? FigureBones.Neck : FigureBones.Head;

        _ownTwist = Twist(role => new Double3(skin.Bones[_ours[role]].Place));
        _theirTwist = Twist(role => new Double3(_source.Bones[_theirs[role]].Place));

        if (_ours.Spine.Count == 0 && _theirs.Spine.Count > 0)
            notes?.Add(
                "the mesh has no bone between hips and neck, so how the trunk of the clip leans and twists against the hips is left out"
            );

        int count = skin.Bones.Count;
        _from = Enumerable.Repeat(-1, count).ToArray();
        _along = Enumerable.Repeat(new DoubleTurn(0, 0, 0, 1), count).ToArray();
        _next = Enumerable.Repeat((-1, -1), count).ToArray();
        foreach ((int bone, int there) in others)
            _from[bone] = there;
        foreach (string role in _ours.Roles.Where(role => _theirs[role] >= 0))
            _from[_ours[role]] = _theirs[role];
        // What moves the spine is told for all of it at once.
        foreach (int bone in _ours.Spine)
            _from[bone] = -1;
        foreach (string side in FigureBones.Sides)
        {
            foreach ((string part, string next) in s_limbs)
                Point(side + part, side + next);
            // A hand without fingers goes on from its forearm.
            if (_next[_ours[side + FigureBones.Hand]].Item1 < 0)
                _along[_ours[side + FigureBones.Hand]] = _along[_ours[side + FigureBones.ForeArm]];
            foreach (string finger in FigureBones.Fingers)
            {
                string last = $"{side}{FigureBones.Hand}{finger}";
                if (_ours[last + "3"] is >= 0 and var end && _ours[last + "2"] is >= 0 and var before)
                    _along[end] = _along[before];
            }
        }

        if (_top == FigureBones.Neck)
            Point(FigureBones.Neck, FigureBones.Head);
    }

    /// <summary>Moves it.</summary>
    /// <param name="skin">The bones of the mesh.</param>
    /// <param name="source">Where the clip is from.</param>
    /// <param name="clip">The clip, or the part of it that is taken.</param>
    /// <param name="named">Bones of the mesh, or roles, with the bones of the clip, or roles, that they are.</param>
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
        var moved = new ClipMoved(skin, source, named, notes);
        if (notes is not null)
            moved.TellLeft(clip, notes, cancellationToken);
        return moved.Move(clip, hold, cancellationToken);
    }

    /// <summary>What the bones of the mesh are, as <see cref="Put"/> knows them.</summary>
    public static FigureBones BonesOf(PolygonSkin skin, PolygonSkin source, IReadOnlyList<KeyValuePair<string, string>> named) =>
        Known(skin, source, named, null).Ours;

    /// <summary>
    /// Which bone is which in both. Where the names of a pair tell two roles, one of them is wrong: those of the mesh are tried first,
    /// and those of the clip when no figure comes of it.
    /// </summary>
    private static (FigureBones Ours, FigureBones Theirs, List<(int, int)> Others) Known(
        PolygonSkin skin,
        PolygonSkin source,
        IReadOnlyList<KeyValuePair<string, string>> named,
        List<string>? notes
    )
    {
        try
        {
            return Try(byMesh: true);
        }
        catch (MalformedFileException) when (named.Any(IsOdd))
        {
            return Try(byMesh: false);
        }

        (FigureBones, FigureBones, List<(int, int)>) Try(bool byMesh)
        {
            var told = new List<string>();
            (Dictionary<string, int> ours, Dictionary<string, int> theirs, List<(int, int)> others) = Said(
                skin,
                source,
                named,
                byMesh
            );
            var known = (
                FigureBones.Of(skin, "the mesh", ours, told),
                FigureBones.Of(source, "the clip", theirs, told, isCarried: false),
                others
            );
            notes?.AddRange(told);
            return known;
        }

        bool IsOdd(KeyValuePair<string, string> pair) =>
            skin.Bones.Any(bone => bone.Name == pair.Key)
            && source.Bones.Any(bone => bone.Name == pair.Value)
            && FigureBones.RoleOf(pair.Key) is string own
            && FigureBones.RoleOf(pair.Value) is string their
            && own != their;
    }

    /// <summary>Tells what the clip does that is not moved: bones that are no part of a figure, and sizes.</summary>
    private void TellLeft(PolygonClip clip, List<string> notes, CancellationToken cancellationToken)
    {
        var taken = _from.Concat(_theirs.Spine).Concat(_theirs.Roles.Select(role => _theirs[role])).ToHashSet();
        int[] rest = [.. clip.Motions.Select(motion => motion.Bone).Where(bone => !taken.Contains(bone))];
        double far = StillPlace * ClipLoop.Height(_source);
        var moves = new HashSet<int>();
        var frames = new ClipFrames(_source, clip);
        for (int frame = 0; frame < clip.Frames && moves.Count < rest.Length; frame++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            frames.Take(frame);
            foreach (int bone in rest)
            {
                (Double3 place, DoubleTurn turn) = _source.OnParent(bone, _their);
                (Double3 at, DoubleTurn turned, _) = frames.OnParent(bone);
                if ((turned * turn.Back).Angle > Still || (at - place).Length() > far)
                    moves.Add(bone);
            }
        }

        if (moves.Count > 0)
            notes.Add(
                $"the clip moves bones that are no part of a figure as it is moved here, which was left out: {ModelClips.Some(NamesOf(moves))}; 'bones' can say which of the mesh goes along with each"
            );
        int[] sized = [.. clip.Motions.Where(motion => !motion.Scales.IsEmpty).Select(motion => motion.Bone)];
        if (sized.Length > 0)
            notes.Add($"the clip changes the size of bones, which was left out: {ModelClips.Some(NamesOf(sized))}");

        string[] NamesOf(IEnumerable<int> bones) => [.. bones.Order().Select(bone => _source.Bones[bone].Name)];
    }

    private PolygonClip Move(PolygonClip clip, Action<int>? hold, CancellationToken cancellationToken)
    {
        int count = _skin.Bones.Count;
        var there = new ClipFrames(_source, clip);
        var here = new ClipFrames(_skin, clip with { Frames = 1, Motions = [] });
        here.Take(0);
        var rest = Enumerable.Range(0, count).Select(bone => _skin.OnParent(bone, _own)).ToArray();
        int hips = _ours[FigureBones.Hips];
        int[] moved = [.. Enumerable.Range(0, count).Where(bone => _from[bone] >= 0 || _ours.Spine.Contains(bone))];
        hold?.Invoke(moved.Length);
        var turns = moved.Select(_ => new Quaternion[clip.Frames]).ToArray();
        var places = moved.Select(_ => new Vector3[clip.Frames]).ToArray();
        var wanted = new DoubleTurn?[count];
        var one = new Double3(1, 1, 1);
        for (int frame = 0; frame < clip.Frames; frame++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            there.Take(frame);
            Stand(0);
            // Collar bones of another build carry the arms round otherwise: the spine makes up for it.
            double twist = 0;
            for (int round = 0; round < 3 && _ours.Spine.Count > 0; round++)
            {
                double off = Twist(there, _theirs, _theirTwist) - Twist(here, _ours, _ownTwist);
                off = Math.IEEERemainder(off, 360);
                if (Math.Abs(off) < 0.01)
                    break;
                Stand(twist += off);
            }

            for (int i = 0; i < moved.Length; i++)
            {
                Quaternion turn = Quaternion.Normalize(here.Turns[moved[i]].ToSingle());
                turns[i][frame] = frame > 0 && Quaternion.Dot(turns[i][frame - 1], turn) < 0 ? Quaternion.Negate(turn) : turn;
                places[i][frame] = here.Places[moved[i]].ToSingle();
            }
        }

        return clip with
        {
            Motions = [.. moved.Select((bone, i) => new PolygonMotion(bone, turns[i], places[i]))],
        };

        void Stand(double twist)
        {
            for (int bone = 0; bone < count; bone++)
                wanted[bone] = _from[bone] >= 0 ? Turn(there, bone) : null;
            Trunk(there, wanted, twist);
            foreach (int bone in here.Order)
            {
                int parent = _skin.Bones[bone].Parent;
                (Double3 place, DoubleTurn turn) = rest[bone];
                if (wanted[bone] is DoubleTurn to)
                    turn = parent < 0 ? to : here.Turns[parent].Back * to;
                here.Put(bone, place, turn, one);
                if (bone == hips)
                    here.Places[bone] = new Double3(_skin.Bones[hips].Place) + (Way(there) * _size);
            }
        }
    }

    /// <summary>By how many degrees the line of the shoulders is turned against that of the hips about the trunk, from rest.</summary>
    private double Twist(ClipFrames at, FigureBones bones, double rest) => Twist(role => at.Places[bones[role]]) - rest;

    private double Twist(Func<string, Double3> place)
    {
        Double3 up = (place(_top) - place(FigureBones.Hips)).Unit();
        Double3 hips = Across(FigureBones.UpLeg);
        Double3 shoulders = Across(FigureBones.Arm);
        return double.RadiansToDegrees(Math.Atan2(Double3.Dot(Double3.Cross(hips, shoulders), up), Double3.Dot(hips, shoulders)));

        Double3 Across(string part)
        {
            Double3 line = place("Left" + part) - place("Right" + part);
            return line - (up * Double3.Dot(line, up));
        }
    }

    /// <summary>How far the hips of the clip are from where they are at rest, as the figure of the mesh looks.</summary>
    private Double3 Way(ClipFrames there)
    {
        int hips = _theirs[FigureBones.Hips];
        return _facing.Turned(there.Places[hips] - new Double3(_source.Bones[hips].Place));
    }

    /// <summary>What a bone of the clip is turned by from its rest, as the figure of the mesh looks.</summary>
    private DoubleTurn FromRest(ClipFrames there, int bone) => _facing * there.Turns[bone] * _their[bone].Back * _facing.Back;

    /// <summary>How a bone of the mesh is turned: laid along the clip's at rest, turned as that is, and pointed to just where it points.</summary>
    private DoubleTurn Turn(ClipFrames there, int bone)
    {
        int from = _from[bone];
        DoubleTurn turn = FromRest(there, from);
        if (_next[bone].Theirs is >= 0 and var next)
        {
            // Bones of some clips leave the end of the one they hang on, so where it points is asked of the next one's place.
            Double3 goes = turn.Turned(_facing.Turned(Line(_source, from, next)));
            Double3 points = _facing.Turned(there.Places[next] - there.Places[from]);
            if (goes.Length() > Nothing && points.Length() > Nothing)
                turn = DoubleTurn.Between(goes.Unit(), points.Unit()) * turn;
        }

        return turn * _along[bone] * _own[bone];
    }

    /// <summary>
    /// The spine: its bones share out what the clip's bend, by their order, and all of it then leans so that the neck stands over
    /// the hips as it does there. What the collar bones do goes along with it.
    /// </summary>
    /// <param name="there">The clip.</param>
    /// <param name="wanted">Takes how the bones are turned.</param>
    /// <param name="twist">By how many degrees the shoulders are turned further about the trunk.</param>
    private void Trunk(ClipFrames there, DoubleTurn?[] wanted, double twist)
    {
        IReadOnlyList<int> ours = _ours.Spine;
        if (ours.Count == 0)
            return;
        int hips = _ours[FigureBones.Hips];
        DoubleTurn low = FromRest(there, _theirs[FigureBones.Hips]);
        Double3 line = _facing.Turned(there.Places[_theirs[_top]] - there.Places[_theirs[FigureBones.Hips]]).Unit();
        if (line == default)
            twist = 0;
        var bent = new DoubleTurn[ours.Count];
        for (int i = 0; i < bent.Length; i++)
        {
            double at = (i + 1.0) * _theirs.Spine.Count / ours.Count;
            int below = Math.Min((int)at, Math.Max(0, _theirs.Spine.Count - 1));
            DoubleTurn a = Bend(below);
            bent[i] =
                DoubleTurn.About(line, twist * (i + 1) / ours.Count)
                * (at - below < Nothing ? a : (Bend(below + 1) * a.Back).Part(at - below) * a);
        }

        // From the hips to the first bone of the spine it is the hips' own; the rest leans until the neck lies on the line.
        int top = _ours[_top];
        Double3 start = low.Turned(Line(_skin, hips, ours[0]));
        Double3 rest = default;
        for (int i = 0; i < bent.Length; i++)
            rest += bent[i].Turned(Line(_skin, ours[i], i + 1 < bent.Length ? ours[i + 1] : top));
        double along = Double3.Dot(line, start);
        double left = (along * along) - Double3.Dot(start, start) + Double3.Dot(rest, rest);
        DoubleTurn lean = new(0, 0, 0, 1);
        if (line != default && left > 0 && rest.Length() > Nothing)
            lean = DoubleTurn.Between(rest.Unit(), ((line * (along + Math.Sqrt(left))) - start).Unit());
        for (int i = 0; i < bent.Length; i++)
            wanted[ours[i]] = lean * bent[i] * _own[ours[i]];
        foreach (string side in FigureBones.Sides)
        {
            if (_ours[side + FigureBones.Shoulder] is >= 0 and var collar && wanted[collar] is DoubleTurn turn)
                wanted[collar] = lean * DoubleTurn.About(line, twist) * turn;
        }

        // The hips themselves are the zeroth.
        DoubleTurn Bend(int number) => number == 0 ? low : FromRest(there, _theirs.Spine[number - 1]);
    }

    private void Point(string role, string next)
    {
        (int bone, int to) = (_ours[role], _ours[next]);
        (int there, int toThere) = (_theirs[role], _theirs[next]);
        if (bone < 0 || to < 0 || there < 0 || toThere < 0)
            return;
        Double3 own = Line(_skin, bone, to);
        Double3 their = _facing.Turned(Line(_source, there, toThere));
        if (own.Length() < Nothing || their.Length() < Nothing)
            return;
        _along[bone] = DoubleTurn.Between(own.Unit(), their.Unit());
        _next[bone] = (to, toThere);
    }

    private static Double3 Line(PolygonSkin skin, int from, int to) =>
        new Double3(skin.Bones[to].Place) - new Double3(skin.Bones[from].Place);

    /// <summary>Where the line from the right to the left thigh points, seen from above, in degrees.</summary>
    private static double Across(PolygonSkin skin, FigureBones bones)
    {
        Double3 line = Line(skin, bones["Right" + FigureBones.UpLeg], bones["Left" + FigureBones.UpLeg]);
        return double.RadiansToDegrees(Math.Atan2(line.Y, line.X));
    }

    /// <summary>What was said of bones: which has which role, and pairs that have none and just turn alike.</summary>
    private static (Dictionary<string, int> Ours, Dictionary<string, int> Theirs, List<(int, int)> Others) Said(
        PolygonSkin skin,
        PolygonSkin source,
        IReadOnlyList<KeyValuePair<string, string>> named,
        bool byMesh
    )
    {
        var ours = new Dictionary<string, int>(StringComparer.Ordinal);
        var theirs = new Dictionary<string, int>(StringComparer.Ordinal);
        var others = new List<(int, int)>();
        foreach ((string own, string their) in named)
        {
            int bone = Number(skin, own, "the mesh");
            int there = Number(source, their, "the clip");
            string? role =
                bone < 0 ? own
                : there < 0 ? their
                : FigureBones.RoleOf(byMesh ? own : their) ?? FigureBones.RoleOf(byMesh ? their : own);
            if (bone < 0 && there < 0)
                throw new MalformedFileException($"neither the mesh nor the clip has a bone '{own}' or '{their}'");
            if (role is null)
            {
                others.Add((bone, there));
                continue;
            }

            if ((bone >= 0 && !ours.TryAdd(role, bone)) || (there >= 0 && !theirs.TryAdd(role, there)))
                throw new MalformedFileException($"'bones' says twice which one is {role}");
        }

        return (ours, theirs, others);

        static int Number(PolygonSkin skin, string name, string whose)
        {
            for (int bone = 0; bone < skin.Bones.Count; bone++)
            {
                if (skin.Bones[bone].Name == name)
                    return bone;
            }

            return FigureBones.IsRole(name)
                ? -1
                : throw new MalformedFileException(
                    $"{whose} has no bone '{FileNode.Cut(name)}'; the nearest is '{FileNode.Nearest(name, [.. skin.Bones.Select(bone => bone.Name)])}'"
                );
        }
    }
}
