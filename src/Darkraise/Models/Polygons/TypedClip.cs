using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;
using Darkraise.Imaging;

namespace Darkraise.Models.Polygons;

/// <summary>Makes the frames of <see cref="AnimateStep"/>.</summary>
[Experimental("DRMODEL001")]
internal sealed class TypedClip
{
    // A leg is never quite straight, and its knee points a little outwards.
    private const double Straight = 0.9995;
    private const double Outwards = 0.12;

    // How often a foot is put on the ground.
    private const int Rounds = 3;

    // How far each joint of a closed hand is bent, in degrees.
    private static readonly double[] s_curl = [70, 90, 60];
    private const double Thumb = 30;

    private static readonly Double3 s_front = new(0, -1, 0);

    private readonly PolygonSkin _skin;
    private readonly AnimateStep _step;
    private readonly List<string>? _notes;
    private readonly FigureBones _bones;
    private readonly DoubleTurn[] _rest;
    private readonly string?[] _roleOf;
    private readonly double _leg;

    // The sides whose leg follows its foot.
    private readonly string[] _planted;
    private readonly Dictionary<string, FootSole> _soles = new(StringComparer.Ordinal);
    private readonly Dictionary<string, KeyTrack> _tracks = new(StringComparer.Ordinal);
    private readonly Dictionary<int, (Double3 Axis, double Degrees)> _curls = [];

    // How each bone is turned from its rest and where it is, in the frame that is made.
    private readonly DoubleTurn[] _turned;
    private readonly Double3[] _places;
    private readonly Dictionary<string, (double Far, int Frame)> _short = new(StringComparer.Ordinal);

    public TypedClip(PolygonMesh mesh, AnimateStep step, List<string>? notes)
    {
        PolygonSkin skin = mesh.Skin!;
        (_skin, _step, _notes) = (skin, step, notes);
        _bones = FigureBones.Of(skin, "the mesh", FigureBones.Given(skin, step.Bones));
        _rest = skin.Turns();
        _leg = _bones.LegOf(skin);
        if (!(_leg > 0))
            throw new MalformedFileException("the legs have no length, by which all ways are told");
        _roleOf = new string?[skin.Bones.Count];
        foreach (string role in _bones.Roles)
            _roleOf[_bones[role]] = role;
        foreach (int bone in _bones.Spine)
            _roleOf[bone] = AnimateStep.Spine;
        (_turned, _places) = (new DoubleTurn[_rest.Length], new Double3[_rest.Length]);
        Type();
        _planted = [.. FigureBones.Sides.Where(side => !_tracks.Keys.Any(track => IsLegOf(side, track)))];
        foreach (string side in _planted)
            _soles.Add(side, FootSole.Of(mesh, _bones[side + FigureBones.Foot], _bones[side + FigureBones.Toe]));
        foreach (string side in FigureBones.Sides)
            Curl(side);
        TellMissing();
    }

    public PolygonClip Make(int frames, CancellationToken cancellationToken)
    {
        int[] order = PolygonSkin.ParentsFirst(_skin.Bones);
        int[] moved = [.. order.Where(bone => _roleOf[bone] is not null)];
        var turns = moved.Select(_ => new Quaternion[frames]).ToArray();
        var places = moved.Select(_ => new Vector3[frames]).ToArray();
        for (int frame = 0; frame < frames; frame++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // A loop ends in just the pose it begins with.
            double at = _step.Loop && frame == frames - 1 ? 0 : frame / (frames - 1.0);
            foreach (int bone in order)
                Put(bone, at, frame);
            for (int i = 0; i < moved.Length; i++)
            {
                Quaternion turn = Quaternion.Normalize((_turned[moved[i]] * _rest[moved[i]]).ToSingle());
                turns[i][frame] = frame > 0 && Quaternion.Dot(turns[i][frame - 1], turn) < 0 ? Quaternion.Negate(turn) : turn;
                places[i][frame] = _places[moved[i]].ToSingle();
            }
        }

        foreach ((string side, (double far, int frame)) in _short)
            _notes?.Add(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"the clip '{_step.As}' asks the {side.ToLowerInvariant()} foot for a place that its leg does not reach: {far:0.##} leg lengths are missing at {frame / (frames - 1.0):0.##}"
                )
            );
        return new PolygonClip(
            _step.As,
            AnimateStep.Rate,
            frames,
            [.. moved.Select((bone, i) => new PolygonMotion(bone, turns[i], places[i])).OrderBy(motion => motion.Bone)]
        );
    }

    private void Put(int bone, double at, int frame)
    {
        int parent = _skin.Bones[bone].Parent;
        DoubleTurn above = parent < 0 ? new(0, 0, 0, 1) : _turned[parent];
        Double3 place = Rest(bone);
        if (parent >= 0)
            place = _places[parent] + above.Turned(place - Rest(parent));
        string? role = _roleOf[bone];
        if (role == FigureBones.Hips && Track("hips") is KeyTrack way)
            place += way.At(at) * _leg;
        _places[bone] = place;
        if (role is null)
        {
            _turned[bone] = above;
            return;
        }

        string? side = FigureBones.Sides.FirstOrDefault(side => role.StartsWith(side, StringComparison.Ordinal));
        string part = side is null ? role : role[side.Length..];
        bool isLegByFoot = side is not null && _planted.Contains(side, StringComparer.Ordinal);
        if (isLegByFoot && part == FigureBones.UpLeg)
            Leg(side!, bone, at, frame);
        else if (isLegByFoot && part == FigureBones.Leg)
        {
            // It was turned with the thigh.
        }
        else if (isLegByFoot && (part is FigureBones.Foot or FigureBones.Toe))
            _turned[bone] = Sole(side!, at, part == FigureBones.Toe);
        else if (Track("aim." + role) is KeyTrack aim && Along(role) is Double3 along)
        {
            // What the bone above does goes on, and from there it takes the shortest way; a turn rolls and bends it further.
            Double3 goes = above.Turned(along);
            Double3 to = aim.At(at);
            _turned[bone] = (to.Length() > 1e-9 ? DoubleTurn.Between(goes, to.Unit()) : new(0, 0, 0, 1)) * above * Turn(role, at);
        }
        else if (role == AnimateStep.Spine)
            _turned[bone] = above * Turn(role, at).Part(1.0 / _bones.Spine.Count);
        else if (_curls.TryGetValue(bone, out (Double3 Axis, double Degrees) curl))
            _turned[bone] =
                above * DoubleTurn.About(curl.Axis, curl.Degrees * (Track("grip." + side)?.At(at).X ?? 0)) * Turn(role, at);
        else
            _turned[bone] = above * Turn(role, at);
    }

    /// <summary>Thigh and shin, so that the ankle gets where it has to be.</summary>
    private void Leg(string side, int thigh, double at, int frame)
    {
        (int shin, int foot) = (_bones[side + FigureBones.Leg], _bones[side + FigureBones.Foot]);
        Double3 hip = _places[thigh];
        FootSole sole = _soles[side];
        (DoubleTurn whole, DoubleTurn toes) = (Sole(side, at, false), Sole(side, at, true));
        Double3 target =
            Rest(foot)
            + ((Track("feet." + side)?.At(at) ?? default) * _leg)
            + sole.Rolled(Pitch(side, at), Turn(side + FigureBones.Foot, at));
        double ground = target.Z + sole.Low;
        (Double3 upper, Double3 lower) = (Rest(shin) - Rest(thigh), Rest(foot) - Rest(shin));
        (double one, double two) = (upper.Length(), lower.Length());
        DoubleTurn hips = _turned[_bones[FigureBones.Hips]];
        Double3 front = hips.Turned(new(side == "Left" ? Outwards : -Outwards, -1, 0)) + whole.Turned(s_front);
        // The skin of a sole may go with the shin too, which turns as the foot is put: so it is put a few times.
        for (int round = 0; round < Rounds; round++)
        {
            Bend();
            target = target with { Z = ground - sole.Lowest(whole, toes, _turned[shin]) };
        }

        double lacks = (Bend() - ((one + two) * Straight)) / _leg;
        if (lacks > 0.01 && lacks > _short.GetValueOrDefault(side).Far)
            _short[side] = (lacks, frame);

        // Turns thigh and shin to where the ankle has to be, and says how far that is from the hip.
        double Bend()
        {
            double wish = (target - hip).Length();
            double far = Math.Clamp(wish, Math.Min(one + two, Math.Abs(one - two)) * (2 - Straight), (one + two) * Straight);
            Double3 way = (target - hip).Unit();
            Double3 pole = front - (way * Double3.Dot(front, way));
            if (pole.Length() < 1e-6)
                pole = hips.Turned(s_front) - (way * Double3.Dot(hips.Turned(s_front), way));
            double along = ((one * one) - (two * two) + (far * far)) / (2 * far);
            Double3 knee = hip + (way * along) + (pole.Unit() * Math.Sqrt(Math.Max(0, (one * one) - (along * along))));
            _turned[thigh] = Toward(hips, upper, knee - hip);
            _turned[shin] = Toward(_turned[thigh], lower, hip + (way * far) - knee);
            return wish;
        }

        static DoubleTurn Toward(DoubleTurn above, Double3 line, Double3 to) =>
            DoubleTurn.Between(above.Turned(line).Unit(), to.Unit()) * above;
    }

    /// <summary>How a foot is turned, or its toes, which stay flat while the heel comes up.</summary>
    private DoubleTurn Sole(string side, double at, bool isToe)
    {
        double pitch = Pitch(side, at);
        DoubleTurn turn = Turn(side + FigureBones.Foot, at) * DoubleTurn.About('x', isToe ? FootSole.OfToes(pitch) : pitch);
        return isToe ? turn * Turn(side + FigureBones.Toe, at) : turn;
    }

    private double Pitch(string side, double at) => Track("pitch." + side)?.At(at).X ?? 0;

    private DoubleTurn Turn(string role, double at)
    {
        if (Track("turn." + role) is not KeyTrack track)
            return new(0, 0, 0, 1);
        Double3 degrees = track.At(at);
        return DoubleTurn.About('z', degrees.Z) * DoubleTurn.About('x', degrees.X) * DoubleTurn.About('y', degrees.Y);
    }

    /// <summary>Where a limb points at rest, or null when nothing tells it.</summary>
    private Double3? Along(string role)
    {
        string side = role.StartsWith("Left", StringComparison.Ordinal) ? "Left" : "Right";
        (int bone, int next) = (
            _bones[role],
            role[side.Length..] switch
            {
                FigureBones.Arm => _bones[side + FigureBones.ForeArm],
                FigureBones.ForeArm => _bones[side + FigureBones.Hand],
                FigureBones.UpLeg => _bones[side + FigureBones.Leg],
                FigureBones.Leg => _bones[side + FigureBones.Foot],
                _ => _bones[role + "Middle1"],
            }
        );
        // A hand without fingers goes on from its forearm.
        Double3 line = next >= 0 ? Rest(next) - Rest(bone) : Rest(bone) - Rest(_bones[side + FigureBones.ForeArm]);
        return line.Length() > 1e-9 ? line.Unit() : null;
    }

    /// <summary>About which axis each joint of the fingers bends to the palm.</summary>
    private void Curl(string side)
    {
        int hand = _bones[side + FigureBones.Hand];
        // From the little finger to the first, which is where the thumb is, with palm and fingers a corner of a box.
        int[] knuckles =
        [
            .. FigureBones
                .Fingers.Skip(1)
                .Select(finger => _bones[$"{side}{FigureBones.Hand}{finger}1"])
                .Where(bone => bone >= 0),
        ];
        int thumb = _bones[$"{side}{FigureBones.Hand}{FigureBones.Fingers[0]}1"];
        if (knuckles.Length == 0)
            return;
        Double3 ahead = knuckles.Aggregate(default(Double3), (sum, bone) => sum + Rest(bone) - Rest(hand)).Unit();
        Double3 across =
            knuckles.Length > 1 ? Rest(knuckles[0]) - Rest(knuckles[^1])
            : thumb >= 0 ? Rest(thumb) - Rest(knuckles[0])
            : default;
        Double3 palm = Double3.Cross(ahead, across).Unit() * (side == "Left" ? 1 : -1);
        if (palm == default)
            return;
        foreach (string finger in FigureBones.Fingers)
        {
            bool isThumb = finger == FigureBones.Fingers[0];
            Double3 line = default;
            for (int joint = 1; joint <= 3; joint++)
            {
                int bone = _bones[$"{side}{FigureBones.Hand}{finger}{joint}"];
                if (bone < 0)
                    continue;
                int next = joint < 3 ? _bones[$"{side}{FigureBones.Hand}{finger}{joint + 1}"] : -1;
                if (next >= 0)
                    line = Rest(next) - Rest(bone);
                Double3 axis = Double3.Cross(line == default ? ahead : line, palm).Unit();
                if (axis != default)
                    _curls[bone] = (axis, isThumb ? Thumb : s_curl[joint - 1]);
            }
        }
    }

    /// <summary>Tells which of the bones that the keys move the figure does not have; those it cannot do without were refused.</summary>
    private void TellMissing()
    {
        string[] missing =
        [
            .. _tracks
                .Keys.Where(track => track.StartsWith("turn.", StringComparison.Ordinal))
                .Select(track => track[5..])
                .Where(role => role == AnimateStep.Spine ? _bones.Spine.Count == 0 : _bones[role] < 0),
            .. FigureBones
                .Sides.Where(side =>
                    _tracks.ContainsKey("grip." + side)
                    && !_curls.Keys.Any(bone => _roleOf[bone]!.StartsWith(side, StringComparison.Ordinal))
                )
                .Select(side => $"the grip of {side}{FigureBones.Hand}, which has no fingers that show its palm"),
        ];
        if (missing.Length > 0)
            _notes?.Add($"the clip '{_step.As}' moves what the mesh has no bones for: {string.Join(", ", missing)}");
    }

    /// <summary>Makes a track of each value, and of a mirrored one its other half.</summary>
    private void Type()
    {
        var typed = new Dictionary<string, List<(double, Double3)>>(StringComparer.Ordinal);
        foreach (PoseKey key in _step.Keys)
            All(key, key.At, false);
        foreach (PoseKey key in _step.Mirror ? _step.Keys : [])
            All(key, key.At + 0.5, true);
        foreach ((string what, List<(double, Double3)> keys) in typed)
            _tracks.Add(what, new KeyTrack(keys, _step.Loop));

        void All(PoseKey key, double at, bool isMirrored)
        {
            // Seen in a mirror a way to the left is one to the right, and so is a turn; a lean forwards stays one.
            if (key.Hips is Vector3 hips)
                Add("hips", Way(hips));
            foreach ((string role, Vector3 turn) in key.Turn)
                Add("turn." + Other(role), isMirrored ? new(turn.X, -turn.Y, -turn.Z) : new(turn));
            foreach ((string role, Vector3 aim) in key.Aim)
                Add("aim." + Other(role), Way(Vector3.Normalize(aim)));
            foreach ((string side, PoseFoot foot) in key.Feet)
            {
                Add("feet." + Other(side), Way(foot.At));
                Add("pitch." + Other(side), new(foot.Pitch, 0, 0));
            }

            foreach ((string side, double grip) in key.Grip)
                Add("grip." + Other(side), new(grip, 0, 0));

            Double3 Way(Vector3 way) => isMirrored ? new(-way.X, way.Y, way.Z) : new(way);
            string Other(string role) =>
                !isMirrored ? role
                : role.StartsWith("Left", StringComparison.Ordinal) ? "Right" + role[4..]
                : role.StartsWith("Right", StringComparison.Ordinal) ? "Left" + role[5..]
                : role;
            void Add(string what, Double3 value)
            {
                if (!typed.TryGetValue(what, out List<(double, Double3)>? keys))
                    typed.Add(what, keys = []);
                keys.Add((at, value));
            }
        }
    }

    private KeyTrack? Track(string what) => _tracks.GetValueOrDefault(what);

    private Double3 Rest(int bone) => new(_skin.Bones[bone].Place);

    private static bool IsLegOf(string side, string track) =>
        track[(track.IndexOf('.') + 1)..] is string role
        && role.StartsWith(side, StringComparison.Ordinal)
        && AnimateStep.IsLeg(role);
}

/// <summary>One value over time: it is at each key what the key says, and between two of them never beyond either.</summary>
[Experimental("DRMODEL001")]
internal sealed class KeyTrack(IReadOnlyList<(double At, Double3 Value)> keys, bool isLoop)
{
    /// <summary>The value at a moment, 0 to 1. Before the first key and behind the last it stays, unless it runs round.</summary>
    public Double3 At(double at)
    {
        int last = keys.Count - 1;
        while (last >= 0 && keys[last].At > at)
            last--;
        if (keys.Count == 1 || (!isLoop && (last < 0 || last == keys.Count - 1)))
            return keys[Math.Max(last, 0)].Value;
        (double from, double to) = (Moment(last), Moment(last + 1));
        double length = to - from;
        double t = (at - from) / length;
        return new(One(v => v.X), One(v => v.Y), One(v => v.Z));

        // A curve of the third degree with slopes that do not let it overshoot: 0 at a peak, else the harmonic mean of both sides.
        double One(Func<Double3, double> of)
        {
            (double p, double q) = (of(Value(last)), of(Value(last + 1)));
            (double u, double v) = (Bend(last, of) * length, Bend(last + 1, of) * length);
            return (((2 * t * t * t) - (3 * t * t) + 1) * p)
                + (((t * t * t) - (2 * t * t) + t) * u)
                + (((-2 * t * t * t) + (3 * t * t)) * q)
                + (((t * t * t) - (t * t)) * v);
        }

        double Bend(int key, Func<Double3, double> of)
        {
            (double before, double after) = (Rise(key - 1, of), Rise(key, of));
            return before * after <= 0 ? 0 : 2 * before * after / (before + after);
        }

        double Rise(int key, Func<Double3, double> of)
        {
            double gap = Moment(key + 1) - Moment(key);
            return gap > 0 ? (of(Value(key + 1)) - of(Value(key))) / gap : 0;
        }
    }

    private int Index(int key) => isLoop ? ((key % keys.Count) + keys.Count) % keys.Count : Math.Clamp(key, 0, keys.Count - 1);

    private double Moment(int key) => keys[Index(key)].At + (isLoop ? Math.Floor((double)key / keys.Count) : 0);

    private Double3 Value(int key) => keys[Index(key)].Value;
}
