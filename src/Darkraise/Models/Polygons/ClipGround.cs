using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Models.Inspection;

namespace Darkraise.Models.Polygons;

/// <summary>
/// Puts clips on the ground at height 0: each is lifted or lowered as a whole until its lowest sole touches it, so that a jump stays
/// one. Feet that are held then stay where they came down for as long as they stand, by bending hip and knee.
/// </summary>
/// <param name="Clips">The names of the clips, or "*" alone for all.</param>
/// <param name="Hold">The feet that are held, "Left" and "Right".</param>
/// <param name="Speed">
/// How fast the figure walks or runs by the clips, in metres a second: a held foot goes back by as much. 0 for one that stays in its
/// place.
/// </param>
[Experimental("DRMODEL001")]
public sealed record GroundStep(IReadOnlyList<string> Clips, IReadOnlyList<string> Hold, double Speed) : PolygonStep
{
    /// <summary>What stands for all clips.</summary>
    internal const string All = "*";

    /// <summary>
    /// Whether the figure is lifted in each moment, as far as anything of its skin would lie in the ground: for one that falls.
    /// </summary>
    public bool Lies { get; init; }

    /// <summary>
    /// When a foot stands, in seconds of the clip, for feet whose moments are not to be measured; a span that ends before it begins
    /// goes over the end of a loop.
    /// </summary>
    public IReadOnlyList<KeyValuePair<string, IReadOnlyList<(double From, double To)>>> Stands { get; init; } = [];

    /// <summary>Which bone is what, such as LeftFoot, for a figure whose names do not tell it.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Bones { get; init; } = [];

    /// <inheritdoc/>
    public override string Name => "ground";

    /// <inheritdoc/>
    /// <exception cref="MalformedFileException">There is no such clip, or a leg that is to be held is not known.</exception>
    public override PolygonMesh Run(
        PolygonMesh mesh,
        PolygonLimits? limits = null,
        CancellationToken cancellationToken = default
    ) => Run(mesh, limits ?? PolygonLimits.Default, null, cancellationToken);

    /// <inheritdoc/>
    internal override void Do(PolygonWork work, CancellationToken cancellationToken) =>
        work.Mesh = Run(work.Mesh, work.Limits, work.Told, cancellationToken);

    private PolygonMesh Run(PolygonMesh mesh, PolygonLimits limits, List<string>? notes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        mesh.Check();
        if (mesh.Skin is null)
            throw new MalformedFileException(PolygonSkin.None);
        if (Speed != 0 && Hold.Count > 0 && ClipGround.LegsOf(mesh.Skin, this) is FigureBones legs)
        {
            if (FigureBones.LooksElsewhere(mesh.Skin, legs) is string elsewhere)
                notes?.Add($"{elsewhere}, and by its speed held feet go back along there");
        }

        string[] names = [.. mesh.Clips.Select(clip => clip.Name)];
        if (Clips.FirstOrDefault(name => name != All && !names.Contains(name, StringComparer.Ordinal)) is string unknown)
            throw new MalformedFileException(ModelClips.Unknown(unknown, names));
        PolygonClip[] put =
        [
            .. mesh.Clips.Select(clip =>
                Clips.Contains(All, StringComparer.Ordinal) || Clips.Contains(clip.Name, StringComparer.Ordinal)
                    ? new ClipGround(mesh, clip, this, cancellationToken).Put(notes)
                    : clip
            ),
        ];
        limits.CheckBoneFrames(put.Sum(clip => clip.BoneFrames));
        return mesh.With(clips: put);
    }
}

/// <summary>One clip that is put on the ground.</summary>
[Experimental("DRMODEL001")]
internal sealed class ClipGround
{
    // A foot is let go within this many seconds, and two moments of standing closer than the other are one.
    private const double LetGo = 0.2;
    private const double SameStand = 0.1;

    // The whole clip lies on its lowest sole, which may be one toe that dips in a single frame. So a foot of a walk that stands for less
    // than this share of the time stands where it goes back with the ground, by half its speed at least, and is no higher above it than
    // the second share of the figure's height; and nowhere else, for the dip itself is a foot that is still on its way.
    private const double HardlyStands = 0.15;
    private const double Hovers = 0.05;

    // In a clip that stays in its place a foot that goes faster than this many heights of the figure a second does not stand, however
    // low it is: it is thrown forwards. Feet that drift while they stand were met at up to 0.8, thrown ones from 3.4 on.
    private const double Thrown = 1.5;

    // Beside such a step one that is slower belongs to the same throw while it goes faster than this.
    private const double StillThrown = 0.3;

    // One that never gets so fast is on its way too when it ends up farther off than this share of the figure's height: it is dragged
    // to another place, and held where it was it would change how the figure stands. Feet that drift end up at most 6 % off.
    private const double Elsewhere = 0.1;

    // A foot that does not stand is at least this share of the figure's height above the ground, or it would count as standing there.
    private const double Clear = 0.012;

    // One that goes somewhere is higher: half way between two frames, where a check may look too, it has to be off the ground already,
    // and there a leg hangs a little lower than in either frame.
    private const double ClearOnItsWay = 0.035;

    // In a clip that stays in its place a foot also stands where it hovers, no higher than Hovers, while it goes no faster than
    // StillThrown and rises or sinks by no more than this many heights a second: a clip that was moved, or typed roughly, has its lowest
    // sole in one moment and its soles a little higher in all others. Between two touches of the ground it takes so many seconds of
    // it, or it is the top of a hop.
    private const double Rises = 0.2;
    private const double HoversFor = 0.2;

    // Two heights of a sole that differ by less than this share of the figure's height are one.
    private const double Level = 0.0005;

    // A held foot that is farther off the ground than this share of the figure's height does not stand, whatever was wanted.
    private const double OffTheGround = 0.01;

    // A foot that stands all through a loop and turns meanwhile, on its toes and back on its heel, ends beside where it began. Up to this
    // share of the figure's height it creeps back over the whole loop; from there on it takes a step, as long as LetGo.
    private const double Creeps = 0.004;

    // How often the feet are put at the most: the skin of a sole that goes with the shin too is elsewhere again once the leg is bent.
    // It is done when no foot that stands had to be moved by more than this share of the figure's height.
    private const int Rounds = 8;
    private const double Settled = 0.0002;

    // A leg is never drawn quite straight: past that no knee bends any more.
    private const double Straight = 0.9995;

    private readonly PolygonMesh _mesh;
    private readonly PolygonSkin _skin;
    private readonly GroundStep _step;
    private readonly PolygonClip _clip;
    private readonly CancellationToken _stop;
    private readonly Leg[] _legs;
    private readonly bool _isLoop;

    // The frames there are: the last of a loop is its first over again.
    private readonly int _count;

    // For each bone that moves by itself, its turn and place in each frame.
    private readonly (Quaternion[] Turns, Vector3[] Places)?[] _moves;

    public ClipGround(PolygonMesh mesh, PolygonClip clip, GroundStep step, CancellationToken cancellationToken)
    {
        (_mesh, _skin, _clip, _step, _stop) = (mesh, mesh.Skin!, clip, step, cancellationToken);
        FigureBones? bones = LegsOf(_skin, step);
        _legs = [.. step.Hold.Select(side => new Leg(side, _skin, bones!))];
        _isLoop = ClipLoop.IsClosed(_skin, clip, cancellationToken);
        _count = _isLoop ? clip.Frames - 1 : clip.Frames;
        _moves = new (Quaternion[], Vector3[])?[_skin.Bones.Count];
        foreach (PolygonMotion motion in clip.Motions)
            _moves[motion.Bone] = (motion.Turns.ToArray(), motion.Places.ToArray());
        // The whole clip is moved by its roots, a held leg by its three bones.
        int[] more =
        [
            .. Enumerable
                .Range(0, _moves.Length)
                .Where(bone => _skin.Bones[bone].Parent < 0)
                .Concat(_legs.SelectMany(leg => (int[])[leg.Hip, leg.Knee, leg.Foot]))
                .Where(bone => _moves[bone] is null),
        ];
        if (more.Length == 0)
            return;
        var frames = new ClipFrames(_skin, clip);
        foreach (int bone in more)
            _moves[bone] = (new Quaternion[clip.Frames], new Vector3[clip.Frames]);
        for (int frame = 0; frame < clip.Frames; frame++)
        {
            frames.Take(frame);
            foreach (int bone in more)
            {
                (Quaternion[] turns, Vector3[] places) = _moves[bone]!.Value;
                turns[frame] = Quaternion.Normalize(frames.Turns[bone].ToSingle());
                places[frame] = frames.Places[bone].ToSingle();
            }
        }
    }

    /// <summary>The legs whose feet a step holds, or null when it holds none.</summary>
    public static FigureBones? LegsOf(PolygonSkin skin, GroundStep step) =>
        step.Hold.Count == 0 ? null : FigureBones.Legs(skin, step.Hold, FigureBones.Given(skin, step.Bones));

    /// <summary>Puts it.</summary>
    /// <param name="notes">Takes the feet that could not be held.</param>
    public PolygonClip Put(List<string>? notes)
    {
        Lift();
        if (_step.Lies)
            Lay();
        if (_legs.Length == 0)
            return Now();
        string[] feet = [.. _legs.Select(leg => _skin.Bones[leg.Foot].Name)];
        ModelFeet soles = Soles(feet);
        (bool[] Thrown, bool[] Waits)[] ways =
        [
            .. soles.Tracks.Select(foot =>
                (Walk(soles) == Vector3.Zero ? Throws(soles, foot) : new bool[_count], new bool[_count])
            ),
        ];
        // A foot that waits is turned otherwise than before.
        if (!_step.Lies && LetOneWait(soles, ways))
            soles = Soles(feet);
        (bool[] Frames, bool IsClear)[] stands =
        [
            .. _legs.Select((leg, i) => Stands(leg, soles, i, ways[i].Thrown, ways[i].Waits)),
        ];
        double height = soles.Height;
        double[][] speeds = [.. soles.Tracks.Select(foot => Speeds(soles, foot))];
        var lacks = new (double Far, int Frame)[_legs.Length];
        double most = double.PositiveInfinity;
        for (int round = 0; round < Rounds && most > Settled * height; round++)
        {
            most = 0;
            if (round > 0)
                soles = Soles(feet);
            Array.Clear(lacks);
            for (int i = 0; i < _legs.Length; i++)
            {
                Double3[] off = Off(soles, soles.Tracks[i], stands[i].Frames, stands[i].IsClear, out double creeps);
                // Before a foot was put once, how far it creeps is not to be told.
                if (round > 0 && creeps > Creeps * height && StepsAt(i, stands, speeds[i]) is int at)
                {
                    stands[i].Frames.AsSpan(at, Math.Max(1, (int)(LetGo * _clip.Rate))).Clear();
                    off = Off(soles, soles.Tracks[i], stands[i].Frames, stands[i].IsClear, out _);
                    notes?.Add(
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"in the clip '{_clip.Name}' the {_legs[i].Side.ToLowerInvariant()} foot turns while it stands and would end beside where it began, so it takes a short step at {at / _clip.Rate:0.##} s"
                        )
                    );
                }

                _stop.ThrowIfCancellationRequested();
                for (int frame = 0; frame < _clip.Frames; frame++)
                {
                    double far = _legs[i].Move(_moves, frame, off[frame % _count]);
                    if (!stands[i].Frames[frame % _count])
                        continue;
                    most = Math.Max(most, off[frame % _count].Length());
                    if (far > lacks[i].Far)
                        lacks[i] = (far, frame);
                }
            }
        }

        for (int i = 0; notes is not null && i < _legs.Length; i++)
        {
            string side = _legs[i].Side.ToLowerInvariant();
            if (!stands[i].Frames.Contains(true))
                notes.Add($"in the clip '{_clip.Name}' the {side} foot stands at no moment, so it is not held");
            else if (lacks[i].Far > OffTheGround * height)
                notes.Add(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"in the clip '{_clip.Name}' the {side} leg does not reach the ground where its foot is to stand: {lacks[i].Far:0.###} m are missing at {lacks[i].Frame / _clip.Rate:0.##} s"
                    )
                );
        }

        return Now();
    }

    private PolygonClip Now() =>
        _clip with
        {
            Motions =
            [
                .. _moves
                    .Index()
                    .Where(one => one.Item is not null)
                    .Select(one => new PolygonMotion(one.Index, one.Item!.Value.Turns, one.Item.Value.Places)
                    {
                        Scales = _clip.Motions.FirstOrDefault(motion => motion.Bone == one.Index)?.Scales ?? default,
                    }),
            ],
        };

    /// <summary>Moves all of it by one height, until the lowest sole there is lies on the ground.</summary>
    private void Lift()
    {
        double lowest = Soles(null)
            .Tracks.SelectMany(foot => foot.Frames)
            .Select(StandingMoments.LowestOf)
            .DefaultIfEmpty(double.PositiveInfinity)
            .Min();
        if (!double.IsFinite(lowest))
            throw new MalformedFileException("the figure has no feet that could be found, so nothing can stand on the ground");
        foreach ((_, Vector3[] places) in _moves.OfType<(Quaternion[] Turns, Vector3[] Places)>())
        {
            for (int frame = 0; frame < places.Length; frame++)
                places[frame].Z -= (float)lowest;
        }
    }

    /// <summary>Lifts each frame until no point of the skin is below the ground.</summary>
    private void Lay()
    {
        var frames = new ClipFrames(_skin, Now());
        var heights = new (double X, double Y, double Z, double At)[_skin.Bones.Count];
        for (int frame = 0; frame < _clip.Frames; frame++)
        {
            _stop.ThrowIfCancellationRequested();
            frames.Take(frame);
            // How high a bone brings a point is the same sum of its three numbers for every point.
            for (int bone = 0; bone < heights.Length; bone++)
            {
                double at = frames.Moved(bone, default).Z;
                heights[bone] = (
                    frames.Moved(bone, new(1, 0, 0)).Z - at,
                    frames.Moved(bone, new(0, 1, 0)).Z - at,
                    frames.Moved(bone, new(0, 0, 1)).Z - at,
                    at
                );
            }

            double lowest = 0;
            for (int point = 0; point < _mesh.Points.Length; point++)
            {
                Vector3 place = _mesh.Points.Span[point];
                FourWeights four = PolygonSkin.Of(_skin.Weights.Span[point]);
                (double height, double all) = (0, 0);
                foreach ((int bone, float weight) in four)
                {
                    (double x, double y, double z, double at) = heights[bone];
                    height += weight * ((x * place.X) + (y * place.Y) + (z * place.Z) + at);
                    all += weight;
                }

                if (all > 0)
                    lowest = Math.Min(lowest, height / all);
            }

            foreach ((_, Vector3[] places) in _moves.OfType<(Quaternion[] Turns, Vector3[] Places)>())
                places[frame].Z -= (float)lowest;
        }
    }

    private ModelFeet Soles(string[]? feet)
    {
        Model model = PolygonToModel.Of(_mesh.With(clips: [Now()]), shared: true, _stop);
        ModelFeet soles = ModelFeet.Of(model, model.Animations[0], [], feet, _clip.Rate, _stop);
        return soles.Tracks.All(foot => foot.Frames.Count == _clip.Frames)
            ? soles
            : throw new ModelLimitExceededException(
                $"the clip '{_clip.Name}' is too long for soles of so many points to be followed"
            );
    }

    private Vector3 Walk(ModelFeet soles) => soles.Travel ?? new Vector3(0, 0, (float)_step.Speed);

    /// <summary>In which frames a foot stands, and whether it has to be clear of the ground in all others.</summary>
    private (bool[] Frames, bool IsClear) Stands(Leg leg, ModelFeet soles, int foot, bool[] thrown, bool[] waits)
    {
        bool[] stands = new bool[_count];
        Vector3 walk = Walk(soles);
        bool isInPlace = walk == Vector3.Zero && !_step.Lies;
        if (Given(leg.Side) is bool[] given)
            return (given, isInPlace);

        StandingFoot found = StandingMoments.Of(soles, walk).Feet[foot];
        bool isHardly = walk != Vector3.Zero && !_step.Lies && found.Share < HardlyStands;
        IReadOnlyList<bool> steps =
            isHardly ? WithTheGround(soles, soles.Tracks[foot], walk)
            : isInPlace ? AlsoWhereItHovers(soles, soles.Tracks[foot], found.Stands)
            : found.Stands;
        for (int step = 0; step < steps.Count; step++)
        {
            bool isStanding = waits[step] || (steps[step] && !thrown[step]);
            stands[step] |= isStanding;
            stands[(step + 1) % _count] |= isStanding;
        }

        for (int step = 0; step < steps.Count; step++)
        {
            // It leaves the ground, be it for a single frame.
            if (thrown[step])
                stands[(step + 1) % _count] = false;
        }

        // A foot that leaves the ground for a moment is still standing.
        int most = (int)(SameStand * _clip.Rate);
        foreach ((int from, int count) in Runs(stands, false).ToArray())
        {
            bool isInside = count < stands.Length && (_isLoop || (from > 0 && from + count < stands.Length));
            // The step that leads into the run counts too.
            isInside = isInside && !Enumerable.Range(from - 1, count + 1).Any(step => thrown[(step + _count) % _count]);
            for (int i = 0; isInside && count <= most && i < count; i++)
                stands[(from + i) % stands.Length] = true;
        }

        return (stands, isInPlace || (isHardly && stands.Contains(true)));
    }

    /// <summary>
    /// From which frames to the next a foot stands in a clip that stays in its place: where it is on the ground, and where it is low
    /// above it and slow for a while.
    /// </summary>
    private bool[] AlsoWhereItHovers(ModelFeet soles, FootTrack foot, IReadOnlyList<bool> stands)
    {
        double[] lowest = [.. foot.Frames.Select(StandingMoments.LowestOf)];
        double[] speeds = Speeds(soles, foot);
        bool[] isLow = new bool[_count];
        for (int step = 0; step < stands.Count; step++)
        {
            double up = Math.Abs(lowest[step + 1] - lowest[step]) * soles.PerSecond / soles.Height;
            isLow[step] =
                Math.Max(lowest[step], lowest[step + 1]) <= Hovers * soles.Height && up <= Rises && speeds[step] <= StillThrown;
        }

        bool[] all = [.. Enumerable.Range(0, _count).Select(step => step < stands.Count && stands[step])];
        foreach ((int from, int count) in Runs(isLow, true).ToArray())
        {
            int[] steps = [.. Enumerable.Range(from, count).Select(step => step % _count)];
            if (count >= HoversFor * _clip.Rate || steps.Any(step => all[step]))
                Array.ForEach(steps, step => all[step] = true);
        }

        return all;
    }

    /// <summary>From which frames to the next a foot goes back about as the ground does, low above it.</summary>
    private static bool[] WithTheGround(ModelFeet soles, FootTrack foot, Vector3 walk)
    {
        walk = new Vector3(walk.X, 0, walk.Z) / (float)soles.PerSecond;
        double[] lowest = [.. foot.Frames.Select(StandingMoments.LowestOf)];
        return
        [
            .. Enumerable
                .Range(0, foot.Frames.Count - 1)
                .Select(step =>
                    Math.Max(lowest[step], lowest[step + 1]) <= Hovers * soles.Height
                    && StandingMoments.Step(foot.Frames[step], foot.Frames[step + 1]) is Vector3 way
                    && (way + walk).Length() <= walk.Length() / 2
                ),
        ];
    }

    /// <summary>From which frames to the next a foot is thrown or dragged to another place.</summary>
    private bool[] Throws(ModelFeet soles, FootTrack foot)
    {
        double[] speeds = Speeds(soles, foot);
        bool[] thrown = new bool[_count];
        foreach ((int from, int length) in Runs([.. speeds.Select(speed => speed > StillThrown)], true))
        {
            int[] steps = [.. Enumerable.Range(from, length).Select(step => step % _count)];
            Vector3 way = steps.Aggregate(
                Vector3.Zero,
                (sum, step) => sum + (StandingMoments.Step(foot.Frames[step], foot.Frames[step + 1]) ?? default)
            );
            if (steps.Any(step => speeds[step] > Thrown) || way.Length() > Elsewhere * soles.Height)
                Array.ForEach(steps, step => thrown[step] = true);
        }

        return thrown;
    }

    /// <summary>
    /// Where both feet are on their way at once and the lower sole stays down, the figure does not leap: its feet slide or are dragged,
    /// and nothing would stand meanwhile. So one stays where it stands until the other is down, and takes its step then: the one that
    /// is down later or, when both are at once, has the shorter way; if there is no time for that, the other.
    /// </summary>
    /// <returns>Whether one waits.</returns>
    private bool LetOneWait(ModelFeet soles, (bool[] Thrown, bool[] Waits)[] ways)
    {
        if (ways.Length != 2 || Walk(soles) != Vector3.Zero)
            return false;
        bool isAny = false;
        // Steps from one frame to the next: a loop has as many as frames, another clip one less.
        int steps = soles.Tracks[0].Frames.Count - 1;
        bool[]?[] given = [.. _legs.Select(leg => Given(leg.Side))];
        for (int foot = 0; foot < ways.Length; foot++)
        {
            for (int step = 0; given[foot] is bool[] frames && step < _count; step++)
                ways[foot].Thrown[step] = step < steps && !(frames[step] && frames[(step + 1) % _count]);
        }

        double[][] lowest = [.. soles.Tracks.Select(foot => (double[])[.. foot.Frames.Select(StandingMoments.LowestOf)])];
        double[] lower = [.. lowest[0].Zip(lowest[1], Math.Min)];
        bool[] both = [.. ways[0].Thrown.Zip(ways[1].Thrown, (one, other) => one && other)];
        foreach ((int from, int length) in Runs(both, true).ToArray())
        {
            // One that waits for an earlier way of the other may stand here already.
            if (!ways.All(way => way.Thrown[from]))
                continue;
            double most = Enumerable.Range(from, length + 1).Max(frame => lower[frame % _count]);
            if (
                most > Hovers * soles.Height
                || most - Math.Max(Before(from, -1), Before(from + length, 1)) > Clear * soles.Height
            )
                continue;
            isAny |= Enumerable
                .Range(0, ways.Length)
                .Where(foot => given[foot] is null)
                .OrderByDescending(foot => Down(RunAt(ways[foot].Thrown, from), from))
                .ThenBy(foot => WayOf(soles.Tracks[foot], RunAt(ways[foot].Thrown, from)))
                .Any(foot => Waits(foot, RunAt(ways[foot].Thrown, from)));
        }

        return isAny;

        // How high the lower sole was before it went up, or is after it came down: from the frame given as far as it goes downhill.
        double Before(int frame, int way)
        {
            double at = lower[frame % _count];
            for (int i = 0; i < _count; i++)
            {
                frame += way;
                if (!_isLoop && (frame < 0 || frame >= _count))
                    break;
                double next = lower[(frame + _count) % _count];
                if (next > at + (Level * soles.Height))
                    break;
                at = Math.Min(at, next);
            }

            return at;
        }

        // How many steps after the one given a way ends.
        int Down((int From, int Count) run, int step) => (run.From + run.Count - 1 - step + _count) % _count;

        (int From, int Count) RunAt(bool[] thrown, int step) =>
            Runs(thrown, true).First(run => (step - run.From + _count) % _count < run.Count);

        double WayOf(FootTrack foot, (int From, int Count) run) =>
            Enumerable
                .Range(run.From, run.Count)
                .Select(step => step % _count)
                .Where(step => step < steps)
                .Aggregate(
                    Vector3.Zero,
                    (sum, step) => sum + (StandingMoments.Step(foot.Frames[step], foot.Frames[step + 1]) ?? default)
                )
                .Length();

        // Lets a foot stand from where its way begins until the other is down, and go then, if there is time for it.
        bool Waits(int foot, (int From, int Count) run)
        {
            (bool[] thrown, bool[] waits) = ways[foot];
            bool[] other = ways[1 - foot].Thrown;
            (int from, int length) = run;
            int wait = Enumerable.Range(0, length).Last(i => other[(from + i) % _count]) + 1;
            // Down is a foot in the frame after the one that its way ends in.
            while (wait < _count && (other[(from + wait) % _count] || other[(from + wait - 1) % _count]))
                wait++;
            // It needs the time for its step, with the other on the ground, and has to be down again before the clip ends.
            int step = Math.Max(length - wait, Math.Max(1, (int)(LetGo * _clip.Rate)));
            int end = wait + step;
            if (
                end >= _count
                || (!_isLoop && from + end >= steps)
                || Enumerable.Range(from + wait, step + 1).Any(at => other[at % _count])
            )
                return false;
            // All that time the clip has it low, for one that is high, as in a kick, cannot stand; and no other way of its own begins.
            if (
                Enumerable.Range(from, end + 1).Any(frame => lowest[foot][frame % _count] > Hovers * soles.Height)
                || Enumerable.Range(from + length, end - length + 1).Any(at => thrown[at % _count])
            )
                return false;
            for (int i = 0; i < end; i++)
                (thrown[(from + i) % _count], waits[(from + i) % _count]) = (i >= wait, i < wait);
            _legs[foot].Keep(_moves, from, wait, step, _count);
            return true;
        }
    }

    /// <summary>In which frames a foot stands by the file, or null when it does not say.</summary>
    private bool[]? Given(string side) =>
        _step.Stands.FirstOrDefault(one => one.Key == side).Value is not IReadOnlyList<(double From, double To)> spans
            ? null
            :
            [
                .. Enumerable
                    .Range(0, _count)
                    .Select(frame => frame / _clip.Rate)
                    .Select(at =>
                        spans.Any(span =>
                            span.To >= span.From ? at >= span.From && at <= span.To : at >= span.From || at <= span.To
                        )
                    ),
            ];

    /// <summary>How fast a foot goes from each frame to the next, in heights of the figure a second.</summary>
    private double[] Speeds(ModelFeet soles, FootTrack foot)
    {
        double[] speeds = new double[_count];
        for (int step = 0; step < foot.Frames.Count - 1; step++)
        {
            Vector3 way = StandingMoments.Step(foot.Frames[step], foot.Frames[step + 1]) ?? default;
            speeds[step] = way.Length() * soles.PerSecond / soles.Height;
        }

        return speeds;
    }

    /// <summary>
    /// The frame from which a foot that stands all the time takes a step: where it goes farthest by itself while every other held foot
    /// stands; never at the ends of the clip. None where there is no such moment, or where the file says when the foot stands.
    /// </summary>
    private int? StepsAt(int foot, (bool[] Frames, bool IsClear)[] stands, double[] speeds)
    {
        int length = Math.Max(1, (int)(LetGo * _clip.Rate));
        if (!stands[foot].IsClear || _step.Stands.Any(one => one.Key == _legs[foot].Side))
            return null;
        IEnumerable<int> starts = Enumerable
            .Range(1, Math.Max(0, _count - length - 1))
            .Where(at =>
                stands.Index().All(one => one.Index == foot || !one.Item.Frames.AsSpan(at - 1, length + 2).Contains(false))
            );
        return starts.Select(at => (int?)at).MaxBy(at => speeds.AsSpan(at!.Value - 1, length + 1).ToArray().Sum());
    }

    /// <summary>
    /// By how much a foot has to be moved in each frame, in the mesh's space, and how far one that stands all through a loop has to
    /// creep to be back where it began, in metres.
    /// </summary>
    private Double3[] Off(ModelFeet soles, FootTrack foot, bool[] stands, bool isClear, out double creeps)
    {
        creeps = 0;
        int count = stands.Length;
        Vector3 walk = Walk(soles) / (float)soles.PerSecond;
        double[] lowest = [.. foot.Frames.Select(StandingMoments.LowestOf)];
        var off = new Double3[count];
        (int From, int Count)[] runs = [.. Runs(stands, true)];
        foreach ((int from, int length) in runs)
        {
            // What the point that carries the foot does against the ground is taken back, step by step.
            Double3 at = default;
            Double3 sum = default;
            for (int i = 0; i < length; i++)
            {
                int frame = (from + i) % count;
                if (i > 0)
                    at -= Slid(frame);
                off[frame] = at;
                sum += at;
            }

            // A walk has no one place to come down on, and neither has a figure that falls, so what is taken back is shared by both
            // ends of the step. A foot that stands all through a loop has to be back where it began when it comes round.
            Double3 middle = walk == Vector3.Zero || _step.Lies ? default : sum * (1.0 / length);
            Double3 round = _isLoop && length == count ? (at - Slid(from)) * (1.0 / count) : default;
            creeps = Math.Max(creeps, round.Length() * count);
            for (int i = 0; i < length; i++)
            {
                int frame = (from + i) % count;
                double low = lowest[frame];
                off[frame] = off[frame] - middle - (round * i) + new Double3(0, 0, double.IsFinite(low) ? -low : 0);
            }
        }

        Swing(off, stands, runs);
        double[] speeds = Speeds(soles, foot);
        for (int frame = 0; frame < count; frame++)
        {
            // Between two steps a sole neither goes through the ground nor, where it has to be clear of it, along it.
            double clear =
                !isClear ? 0
                : Math.Max(speeds[frame], speeds[(frame - 1 + count) % count]) > StillThrown ? ClearOnItsWay * soles.Height
                : Clear * soles.Height;
            if (!stands[frame] && lowest[frame] + off[frame].Z < clear)
                off[frame] = off[frame] with { Z = clear - lowest[frame] };
        }

        return off;

        // How far the foot slid over the ground since the frame before; that of a loop's first is the one before its last.
        Double3 Slid(int frame)
        {
            int before = (frame - 1 + count) % count;
            Vector3 slid = StandingMoments.Step(foot.Frames[before], foot.Frames[before + 1]) ?? -walk;
            slid = PolygonMesh.ZUp(slid + walk);
            return new Double3(slid.X, slid.Y, 0);
        }
    }

    /// <summary>Lets go of a foot after it stood, and takes hold of it before it does, without a jerk.</summary>
    private void Swing(Double3[] off, bool[] stands, (int From, int Count)[] runs)
    {
        if (runs.Length == 0)
            return;
        int count = off.Length;
        double most = Math.Max(1, LetGo * _clip.Rate);
        Double3[] held = [.. off];
        foreach ((int from, int length) in Runs(stands, false))
        {
            bool isAfter = _isLoop || from > 0;
            bool isBefore = _isLoop || from + length < count;
            double window = isAfter && isBefore ? Math.Min(length + 1, most) : most;
            Double3 last = isAfter ? held[(from - 1 + count) % count] : default;
            Double3 next = isBefore ? held[(from + length) % count] : default;
            for (int i = 0; i < length; i++)
                off[(from + i) % count] = (last * Left((i + 1) / window)) + (next * Left((length - i) / window));
        }

        static double Left(double way)
        {
            double at = Math.Clamp(way, 0, 1);
            return 1 - (at * at * (3 - (2 * at)));
        }
    }

    /// <summary>The runs of frames that are as asked for; of a loop one may go over its end.</summary>
    private IEnumerable<(int From, int Count)> Runs(bool[] frames, bool wanted)
    {
        int count = frames.Length;
        if (frames.All(frame => frame == wanted))
        {
            yield return (0, count);
            yield break;
        }

        int start = _isLoop ? Enumerable.Range(0, count).First(i => frames[i] != wanted) : 0;
        int from = -1;
        for (int i = 0; i <= count; i++)
        {
            bool isIn = i < count && frames[(start + i) % count] == wanted;
            if (isIn && from < 0)
                from = i;
            if (isIn || from < 0)
                continue;
            yield return ((start + from) % count, i - from);
            from = -1;
        }
    }

    /// <summary>A leg: its three bones and all that hangs on them.</summary>
    private sealed class Leg
    {
        // For each bone of the skin: 1 what goes with the thigh, 2 with the shin, 3 with the foot, 0 what is no part of it.
        private readonly byte[] _with;

        public Leg(string side, PolygonSkin skin, FigureBones bones)
        {
            Side = side;
            (Hip, Knee, Foot) = (bones[side + FigureBones.UpLeg], bones[side + FigureBones.Leg], bones[side + FigureBones.Foot]);
            _with = new byte[skin.Bones.Count];
            foreach (int bone in PolygonSkin.ParentsFirst(skin.Bones))
            {
                int parent = skin.Bones[bone].Parent;
                _with[bone] =
                    bone == Hip ? (byte)1
                    : bone == Knee ? (byte)2
                    : bone == Foot ? (byte)3
                    : parent < 0 ? (byte)0
                    : _with[parent];
            }

            // Where the toes are at rest is in front: that way a straight leg bends.
            int toe = bones[side + FigureBones.Toe];
            Double3 front = toe < 0 ? new(0, -1, 0) : new Double3(skin.Bones[toe].Place - skin.Bones[Foot].Place);
            front = new Double3(front.X, front.Y, 0).Unit();
            _front = skin.Turns()[Hip].Back.Turned(front == default ? new(0, -1, 0) : front);
        }

        // As the thigh sees it.
        private readonly Double3 _front;

        /// <summary>
        /// Leaves the foot turned as it is in one frame for as long as it waits, and turns it to where it is to be during its step.
        /// </summary>
        /// <param name="moves">The clip's bones.</param>
        /// <param name="from">The frame from which it waits.</param>
        /// <param name="wait">For how many frames.</param>
        /// <param name="step">In how many frames it goes then.</param>
        /// <param name="count">The frames there are; a loop has its first once more behind them.</param>
        public void Keep((Quaternion[] Turns, Vector3[] Places)?[] moves, int from, int wait, int step, int count)
        {
            Vector3[] ankle = moves[Foot]!.Value.Places;
            for (int bone = 0; bone < moves.Length; bone++)
            {
                if (_with[bone] != 3 || moves[bone] is not (Quaternion[] turns, Vector3[] places))
                    continue;
                (Quaternion turn, Vector3 beside) = (turns[from], places[from] - ankle[from]);
                for (int i = 1; i < wait + step; i++)
                {
                    int frame = (from + i) % count;
                    float at = Math.Clamp((i - wait) / (float)step, 0, 1);
                    at = at * at * (3 - (2 * at));
                    Quaternion turned = Quaternion.Slerp(turn, turns[frame], at);
                    turns[frame] = Quaternion.Dot(turned, turns[frame]) < 0 ? Quaternion.Negate(turned) : turned;
                    places[frame] = ankle[frame] + Vector3.Lerp(beside, places[frame] - ankle[frame], at);
                    if (frame == 0 && turns.Length > count)
                        (turns[count], places[count]) = (turns[0], places[0]);
                }
            }
        }

        public string Side { get; }
        public int Hip { get; }
        public int Knee { get; }
        public int Foot { get; }

        /// <summary>Moves the foot in one frame, turned as it is, and lets hip and knee follow.</summary>
        /// <returns>By how much it stays short of where it was to be, in metres.</returns>
        public double Move((Quaternion[] Turns, Vector3[] Places)?[] moves, int frame, Double3 by)
        {
            if (by.Length() < 1e-7)
                return 0;
            Double3 hip = Place(Hip);
            Double3 knee = Place(Knee);
            Double3 foot = Place(Foot);
            (double thigh, double shin) = ((knee - hip).Length(), (foot - knee).Length());
            Double3 was = foot - hip;
            Double3 wish = was + by;
            if (thigh < 1e-6 || shin < 1e-6 || was.Length() < 1e-6 || wish.Length() < 1e-6)
                return by.Length();
            // One that is longer than it can be drawn by now keeps its length.
            double most = Math.Max((thigh + shin) * Straight, Math.Min(was.Length(), thigh + shin));
            double far = Math.Clamp(wish.Length(), Math.Min(most, Math.Abs(thigh - shin) * (2 - Straight)), most);
            Double3 way = wish.Unit();
            DoubleTurn swing = DoubleTurn.Between(was.Unit(), way);
            // The knee stays on the side it is on, but for one that is straight or bends backwards: it goes to the front.
            Double3 upper = swing.Turned(knee - hip);
            Double3 aside = upper - (way * Double3.Dot(upper, way));
            Double3 front = swing.Turned(DoubleTurn.Of(moves[Hip]!.Value.Turns[frame])!.Value.Turned(_front));
            front = (front - (way * Double3.Dot(front, way))).Unit();
            aside = (aside + (front * Math.Max(0, (0.02 * thigh) - Double3.Dot(aside, front)))).Unit();
            double along = ((thigh * thigh) - (shin * shin) + (far * far)) / (2 * far);
            double aloof = Math.Sqrt(Math.Max(0, (thigh * thigh) - (along * along)));
            Double3 newKnee = hip + (way * along) + (aside * aloof);
            Double3 newFoot = hip + (way * far);
            DoubleTurn first = DoubleTurn.Between(upper.Unit(), (newKnee - hip).Unit()) * swing;
            DoubleTurn second = DoubleTurn.Between(swing.Turned(foot - knee).Unit(), (newFoot - newKnee).Unit()) * swing;
            for (int bone = 0; bone < moves.Length; bone++)
            {
                if (_with[bone] == 0 || moves[bone] is not (Quaternion[] turns, Vector3[] places))
                    continue;
                var place = new Double3(places[frame]);
                (Double3 put, DoubleTurn? turn) = _with[bone] switch
                {
                    1 => (hip + first.Turned(place - hip), first),
                    2 => (newKnee + second.Turned(place - knee), second),
                    _ => (place + (newFoot - foot), (DoubleTurn?)null),
                };
                places[frame] = put.ToSingle();
                if (turn is not DoubleTurn more)
                    continue;
                Quaternion turned = Quaternion.Normalize((more * DoubleTurn.Of(turns[frame])!.Value).ToSingle());
                turns[frame] = Quaternion.Dot(turned, turns[frame]) < 0 ? Quaternion.Negate(turned) : turned;
            }

            return (hip + wish - newFoot).Length();

            Double3 Place(int bone) => new(moves[bone]!.Value.Places[frame]);
        }
    }
}
