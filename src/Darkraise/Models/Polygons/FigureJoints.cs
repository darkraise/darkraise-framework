using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Models.Editing;
using Darkraise.Models.Rendering;

namespace Darkraise.Models.Polygons;

/// <summary>Finds the joints of a two-legged figure from the marks of a <see cref="SkeletonStep"/>.</summary>
[Experimental("DRMODEL001")]
internal sealed class FigureJoints
{
    // Shares of the figure's height, but for the spine's, which are of the way from the hips to the neck. They were set on
    // six figures with rigs of their own.
    private const double HipsOverLegs = 0.041,
        CollarBeside = 0.018,
        FootHeight = 0.05,
        ToeInFoot = 0.3;

    // How far from the ankle something that does not hang together with the foot on the floor still counts as a part of it, as the
    // cap of a shoe does. A staff or a train stands farther off.
    private const double HeelBehind = 0.07,
        FootBefore = 0.25,
        FootBeside = 0.1;

    // The longest foot: what lies under the ankle counts as far as this, for it may go on as a train or a plate.
    private const double LongestBehind = 0.15,
        LongestBefore = 0.35;
    private static readonly double[] Spine = [0.277, 0.558, 0.84];

    // Where the second and third bone of a finger begin, of the way from the knuckle to the tip.
    private static readonly double[] Finger = [0, 0.45, 0.75];
    private const int CubesHigh = 200;
    private const double SteepestView = 30;

    private readonly PolygonMesh _mesh;
    private readonly SkeletonStep _step;
    private readonly CancellationToken _cancellationToken;
    private readonly Dictionary<string, Vector2> _marks;
    private readonly ModelCamera _camera;
    private readonly SolidGrid _solid;
    private readonly double _floor;
    private readonly double _height;

    // The bones that were there and stay.
    private HashSet<string> _there = [];
    private readonly Dictionary<string, Double3> _at = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DoubleTurn> _turn = new(StringComparer.Ordinal);

    // Where the figure's left, its front and up lie.
    private Double3 _left;
    private Double3 _front;
    private static readonly Double3 Up = new(0, 0, 1);

    private FigureJoints(PolygonMesh mesh, SkeletonStep step, PolygonLimits limits, CancellationToken cancellationToken)
    {
        (_mesh, _step, _cancellationToken) = (mesh, step, cancellationToken);
        _marks = step.Marks.ToDictionary(mark => mark.Key, mark => mark.Value, StringComparer.Ordinal);
        _camera = step.View.CameraOf(mesh);
        (Vector3 low, Vector3 high) = mesh.Bounds();
        (_floor, _height) = (low.Z, (double)high.Z - low.Z);
        _solid = SolidGrid.Of(mesh, _height / CubesHigh, limits.MaxCubes, cancellationToken);
        (double sin, double cos) = Math.SinCos(double.DegreesToRadians(step.View.Turn));
        (_left, _front) = (new(cos, sin, 0), new(sin, -cos, 0));
    }

    /// <summary>The mesh with the bones.</summary>
    /// <exception cref="BoneException">A mark or the view is wrong.</exception>
    public static PolygonMesh Find(PolygonMesh mesh, SkeletonStep step, PolygonLimits limits, CancellationToken cancellationToken)
    {
        PolygonBone[] there = [.. mesh.Skin?.Bones ?? []];
        string[] marks = [.. step.Marks.Select(mark => mark.Key)];
        (string Bone, string? Parent)[] wanted = JointMarks.Bones(marks, [.. there.Select(bone => bone.Name)]);
        bool body = JointMarks.HasBody(marks);
        if (WrongView(step.View, body) is (string key, string why))
            throw new BoneException(key, why);
        var known = there.Where(_ => !body).Select(bone => bone.Name).ToHashSet(StringComparer.Ordinal);
        if (known.Count + wanted.Count(one => !known.Contains(one.Bone)) is int count && count > limits.MaxBones)
            throw new ModelLimitExceededException($"there would be {count} bones, allowed are {limits.MaxBones}");
        foreach ((string mark, Vector2 at) in step.Marks)
        {
            // Written so that a number that is none is refused too.
            if (!(at.X >= 0 && at.Y >= 0 && at.X <= step.View.Size && at.Y <= step.View.Size))
                throw JointMarks.Refuse(mark, $"it lies outside the picture, which has {step.View.Size} dots a side");
        }

        (Vector3 low, Vector3 high) = mesh.Points.Length > 0 ? mesh.Bounds() : default;
        if (!(high.Z - low.Z > 1e-6f))
            throw new BoneException("marks", "the mesh has no height, so there is no figure to mark");
        var joints = new FigureJoints(mesh, step, limits, cancellationToken);
        if (body)
            joints.PlaceBody();
        else
            joints.Take(there);
        joints.PlaceFingers();
        if (body)
            joints.TurnBody();
        joints.TurnFingers();
        return mesh.With(skin: joints.Skin(wanted, body ? null : mesh.Skin));
    }

    /// <summary>What a view cannot be marked for, with its key, or null.</summary>
    public static (string Key, string Why)? WrongView(PolygonView view, bool body) =>
        view.Pose.Count > 0 ? ("view", $"the figure is marked at rest, and '{view.Name}' shows it in a pose")
        : view.On.Count > 0
            ? ("view", $"'{view.Name}' is framed by bones, which these marks are to make; 'box' frames a part without them")
        : body && Math.Abs(view.Up) > SteepestView
            ? (
                "view",
                $"the body is marked on a picture of its front, and '{view.Name}' looks from {view.Up.ToString(CultureInfo.InvariantCulture)} degrees up; at most {SteepestView} will do"
            )
        : null;

    private PolygonSkin Skin((string Bone, string? Parent)[] wanted, PolygonSkin? old)
    {
        // A finger that is marked anew keeps its bones, in their new places.
        var again = wanted.Select(one => one.Bone).Where(_there.Contains).ToHashSet(StringComparer.Ordinal);
        PolygonBone[] before =
        [
            .. (old?.Bones ?? []).Select(bone =>
                again.Contains(bone.Name)
                    ? bone with
                    {
                        Place = _at[bone.Name].ToSingle(),
                        Turn = _turn[bone.Name].ToSingle(),
                    }
                    : bone
            ),
        ];
        wanted = [.. wanted.Where(one => !again.Contains(one.Bone))];
        var numbers = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (PolygonBone bone in before)
            numbers.Add(bone.Name, numbers.Count);
        foreach ((string bone, _) in wanted)
            numbers.Add(bone, numbers.Count);
        return new PolygonSkin
        {
            Bones =
            [
                .. before,
                .. wanted.Select(one => new PolygonBone(
                    one.Bone,
                    one.Parent is string parent ? numbers[parent] : -1,
                    _at[one.Bone].ToSingle(),
                    _turn[one.Bone].ToSingle()
                )),
            ],
            Armature = old?.Armature ?? PolygonSkin.UsualArmature,
            Weights = old?.Weights ?? new JointInfluences[_mesh.Points.Length],
        };
    }

    private void Take(PolygonBone[] there)
    {
        _there = [.. there.Select(bone => bone.Name)];
        foreach (PolygonBone bone in there)
        {
            _at[bone.Name] = new Double3(bone.Place);
            _turn[bone.Name] = DoubleTurn.Of(bone.Turn) ?? default;
        }

        // A hand may be marked on a picture from anywhere, so the figure's left is asked of its bones.
        if (!_at.TryGetValue("LeftHand", out Double3 left) || !_at.TryGetValue("RightHand", out Double3 right))
            return;
        Double3 across = left - right;
        across = across with { Z = 0 };
        if (Double3.Dot(across, across) > 0)
            _left = across.Unit();
    }

    private void PlaceBody()
    {
        _at["Neck"] = Marked("neck");
        _at["Head"] = Marked("head");
        foreach (string side in JointMarks.Sides)
        {
            foreach ((string mark, string bone) in JointMarks.Limbs)
                _at[side + bone] = Marked(side + mark);
        }

        foreach (string side in JointMarks.Sides)
            PlaceToe(side);
        (Double3 neck, Double3 legs) = (_at["Neck"], (_at["LeftUpLeg"] + _at["RightUpLeg"]) * 0.5);
        Double3 hips = legs with { Z = legs.Z + (HipsOverLegs * _height) };
        // Between the legs' joints the figure may be deeper than at them.
        if (Middle(hips - (_front * (2 * Reach)), _front, 4 * Reach) is Double3 middle)
            hips = middle;
        _at["Hips"] = hips;
        for (int i = 0; i < Spine.Length; i++)
            _at[i == 0 ? "Spine" : $"Spine{i}"] = hips + ((neck - hips) * Spine[i]);
        // The back of the head is often hair, so the skull lies nearer to the neck's line than to the middle of all.
        Double3 head = _at["Head"];
        _at["Head"] = head + (_front * (Double3.Dot(neck - head, _front) * 2 / 3));
        foreach (string side in JointMarks.Sides)
            _at[side + "Shoulder"] = (neck + (Outwards(side) * (CollarBeside * _height))) with
            {
                Z = (_at[side + "Arm"].Z + neck.Z) / 2,
            };
    }

    /// <summary>The ball of the foot lies a share of the foot's length behind its front; a mark on the front cannot tell.</summary>
    private void PlaceToe(string side)
    {
        (Double3 toe, Double3 other) = (_at[side + "ToeBase"], _at[JointMarks.Other(side) + "ToeBase"]);
        Double3 ankle = _at[side + "Foot"];
        (double beside, double heel) = (Double3.Dot(ankle, _left), Double3.Dot(ankle, _front));
        (double own, double others) = (Double3.Dot(toe, _left), Double3.Dot(other, _left));
        (double back, double front) = (double.PositiveInfinity, double.NegativeInfinity);
        foreach (
            List<(double Across, double Along)> piece in OnTheFloor(across => Math.Abs(across - own) <= Math.Abs(across - others))
        )
        {
            bool isUnder =
                piece.Min(at => at.Across) <= beside
                && piece.Max(at => at.Across) >= beside
                && piece.Min(at => at.Along) <= heel
                && piece.Max(at => at.Along) >= heel;
            foreach ((double across, double along) in piece)
            {
                double counted = along;
                if (isUnder)
                    counted = Math.Clamp(along, heel - (LongestBehind * _height), heel + (LongestBefore * _height));
                else if (
                    across < Math.Min(own, beside) - (FootBeside * _height)
                    || across > Math.Max(own, beside) + (FootBeside * _height)
                    || along < heel - (HeelBehind * _height)
                    || along > heel + (FootBefore * _height)
                )
                    continue;
                (back, front) = (Math.Min(back, counted), Math.Max(front, counted));
            }
        }

        // A foot in the air has no point on the floor, and keeps the middle.
        if (front > double.NegativeInfinity)
            _at[side + "ToeBase"] = toe + (_front * (front - (ToeInFoot * (front - back)) - Double3.Dot(toe, _front)));
    }

    /// <summary>What of the mesh is as low as a foot, in the pieces that hang together there: how far to the left and before.</summary>
    /// <param name="counts">Whether a point so far to the left counts.</param>
    private List<(double Across, double Along)>[] OnTheFloor(Func<double, bool> counts)
    {
        ReadOnlySpan<Vector3> points = _mesh.Points.Span;
        double top = _floor + (FootHeight * _height);
        // Points on one place are one, for a model often comes with its faces apart.
        var numbers = new Dictionary<Vector3, int>();
        int[] low = new int[points.Length];
        for (int i = 0; i < low.Length; i++)
        {
            low[i] = -1;
            if (points[i].Z >= top || !counts(Double3.Dot(new Double3(points[i]), _left)))
                continue;
            if (!numbers.TryGetValue(points[i], out low[i]))
                numbers.Add(points[i], low[i] = numbers.Count);
        }

        _cancellationToken.ThrowIfCancellationRequested();
        var together = new Groups(numbers.Count);
        int first = 0;
        foreach (int size in _mesh.Sizes.Span)
        {
            int last = -1;
            foreach (int point in _mesh.Corners.Span.Slice(first, size))
            {
                int number = low[point];
                if (number >= 0 && last >= 0)
                    together.Join(last, number);
                last = number >= 0 ? number : last;
            }

            first += size;
        }

        _cancellationToken.ThrowIfCancellationRequested();
        int[] pieceOf = together.Numbers(out int count);
        List<(double, double)>[] pieces = [.. Enumerable.Range(0, count).Select(_ => new List<(double, double)>())];
        foreach ((Vector3 point, int number) in numbers)
        {
            var at = new Double3(point);
            pieces[pieceOf[number]].Add((Double3.Dot(at, _left), Double3.Dot(at, _front)));
        }

        return pieces;
    }

    private void PlaceFingers()
    {
        foreach (string side in JointMarks.Sides.Where(side => JointMarks.FingerSide(_marks.Keys, side) == side))
        {
            foreach (string finger in JointMarks.FingersOf(_marks.Keys, side, _there))
            {
                (string knuckle, string tip) = (JointMarks.Knuckle(side, finger), JointMarks.Tip(side, finger));
                (Double3 from, Double3 to) = (Marked(knuckle, seen: true), Marked(tip, seen: true));
                for (int i = 0; i < JointMarks.Joints; i++)
                {
                    // Where the line leaves a bent finger the place between counts.
                    Vector2 mark = Vector2.Lerp(_marks[knuckle], _marks[tip], (float)Finger[i]);
                    _at[JointMarks.Finger(side, finger, i + 1)] =
                        i == 0 ? from : Seen(mark, seen: true) ?? (from + ((to - from) * Finger[i]));
                }

                _at[tip] = to;
            }
        }

        foreach (string side in JointMarks.Sides.Where(side => JointMarks.FingerSide(_marks.Keys, side) != side))
        {
            string marked = JointMarks.Other(side);
            foreach (string finger in JointMarks.FingersOf(_marks.Keys, side, _there))
            {
                for (int i = 1; i <= JointMarks.Joints; i++)
                    Mirror(JointMarks.Finger(marked, finger, i), JointMarks.Finger(side, finger, i));
                Mirror(JointMarks.Tip(marked, finger), JointMarks.Tip(side, finger));

                void Mirror(string from, string to)
                {
                    Double3 off = _at[from] - _at[marked + "Hand"];
                    Double3 at = _at[side + "Hand"] + off - (_left * (2 * Double3.Dot(off, _left)));
                    _at[to] = Near(at)
                        ? at
                        : throw JointMarks.Refuse(
                            JointMarks.Knuckle(marked, finger),
                            $"mirrored to the other hand it lies beside the figure; mark '{JointMarks.Knuckle(side, finger)}' too"
                        );
                }
            }
        }
    }

    /// <summary>
    /// Every bone looks along its own Y to the next one. How it is rolled about that line comes from a figure that stands
    /// straight with its arms out, by the shortest turn from there, so that bones of all figures are rolled alike.
    /// </summary>
    private void TurnBody()
    {
        DoubleTurn trunk = Frame(_left, Up);
        DoubleTurn leg = Frame(_left, Up * -1);
        DoubleTurn foot = Frame(_left, _front);
        string[] spine = ["Hips", "Spine", "Spine1", "Spine2", "Neck", "Head"];
        for (int i = 0; i + 1 < spine.Length; i++)
            Aim(spine[i], trunk, _at[spine[i + 1]]);
        _turn["Head"] = trunk;
        foreach (string side in JointMarks.Sides)
        {
            Aim(side + "UpLeg", leg, _at[side + "Leg"]);
            Aim(side + "Leg", leg, _at[side + "Foot"]);
            Aim(side + "Foot", foot, _at[side + "ToeBase"]);
            Double3 along = _at[side + "ToeBase"] - _at[side + "Foot"];
            along = along with { Z = 0 };
            Aim(side + "ToeBase", foot, _at[side + "ToeBase"] + (Double3.Dot(along, along) > 0 ? along.Unit() : _front));
            // The palm looks down then, along Z.
            Double3 outwards = Outwards(side);
            DoubleTurn arm = Frame(Double3.Cross(outwards, Up * -1), outwards);
            Aim(side + "Shoulder", arm, _at[side + "Arm"]);
            Aim(side + "Arm", arm, _at[side + "ForeArm"]);
            Aim(side + "ForeArm", arm, _at[side + "Hand"]);
            Double3 hand = _at[side + "Hand"];
            Double3[] knuckles =
            [
                .. JointMarks
                    .FingersOf(_marks.Keys, side, _there)
                    .Where(finger => finger != JointMarks.Fingers[0])
                    .Select(finger => _at[JointMarks.Finger(side, finger, 1)]),
            ];
            Aim(
                side + "Hand",
                arm,
                knuckles.Length > 0
                    ? knuckles.Aggregate((a, b) => a + b) * (1.0 / knuckles.Length)
                    : hand + hand - _at[side + "ForeArm"]
            );
        }
    }

    private void TurnFingers()
    {
        foreach (string side in JointMarks.Sides)
        {
            foreach (string finger in JointMarks.FingersOf(_marks.Keys, side, _there))
            {
                DoubleTurn turn = _turn[side + "Hand"];
                for (int i = 1; i <= JointMarks.Joints; i++)
                {
                    string next = i < JointMarks.Joints ? JointMarks.Finger(side, finger, i + 1) : JointMarks.Tip(side, finger);
                    turn = Aim(JointMarks.Finger(side, finger, i), turn, _at[next]);
                }
            }
        }
    }

    private DoubleTurn Aim(string bone, DoubleTurn from, Double3 to)
    {
        Double3 way = to - _at[bone];
        if (!(Double3.Dot(way, way) > 1e-12 * _height * _height))
            throw new BoneException("marks", $"the joints of '{bone}' and of the bone after it lie on one place");
        return _turn[bone] = DoubleTurn.Between(from.Turned(new Double3(0, 1, 0)), way.Unit()) * from;
    }

    /// <summary>The turn that takes the axes X and Y to two directions that stand across.</summary>
    private static DoubleTurn Frame(Double3 x, Double3 y)
    {
        DoubleTurn first = DoubleTurn.Between(new Double3(1, 0, 0), x);
        // What is left is a turn about X, and for one of half a circle X is an axis as good as any.
        Double3 now = first.Turned(new Double3(0, 1, 0));
        double degrees = double.RadiansToDegrees(Math.Atan2(Double3.Dot(Double3.Cross(now, y), x), Double3.Dot(now, y)));
        return DoubleTurn.About(x, degrees) * first;
    }

    private Double3 Outwards(string side) => side == JointMarks.Left ? _left : _left * -1;

    /// <summary>The middle of the figure at a mark, or at its mirror image.</summary>
    /// <param name="mark">The name of the mark.</param>
    /// <param name="seen">
    /// Whether it lies in what the picture shows there. A finger does, whatever is behind it; the body goes on under its
    /// clothes, so there the longest way inside counts.
    /// </param>
    private Double3 Marked(string mark, bool seen = false)
    {
        if (_marks.TryGetValue(mark, out Vector2 at))
            return Seen(at, seen)
                ?? throw JointMarks.Refuse(mark, $"it lies beside the figure on the picture '{_step.View.Name}'");
        string side = mark.StartsWith(JointMarks.Left, StringComparison.Ordinal) ? JointMarks.Left : JointMarks.Right;
        string marked = JointMarks.Other(side) + mark[side.Length..];
        Vector2 other = _marks[marked];
        return Seen(other with { X = (2 * _marks["neck"].X) - other.X })
            ?? throw JointMarks.Refuse(
                marked,
                $"mirrored at the neck it lies beside the figure; mark the {side.ToLowerInvariant()} side too"
            );
    }

    private double Reach => (new Double3(_mesh.Bounds().To) - new Double3(_mesh.Bounds().From)).Length();

    private Double3? Seen(Vector2 mark, bool seen = false)
    {
        Ray ray = ModelPicking.RayThrough(_camera, mark.X, mark.Y, _step.View.Size, _step.View.Size);
        return Middle(
            new Double3(PolygonMesh.ZUp(ray.Origin)),
            new Double3(PolygonMesh.ZUp(ray.Direction)).Unit(),
            _camera.Far,
            seen
        );
    }

    /// <summary>
    /// The middle of the longest way that a line goes inside the figure, or of the first one, or null when it passes the figure
    /// by more than a cube.
    /// </summary>
    private Double3? Middle(Double3 from, Double3 way, double reach, bool first = false)
    {
        if (Longest(from) is not (double start, double end))
        {
            Double3 across = Double3.Cross(way, Math.Abs(way.Z) < 0.9 ? Up : _front).Unit() * _solid.Side;
            Double3 along = Double3.Cross(way, across);
            (double, double)? best = null;
            for (int i = 0; i < 9; i++)
            {
                if (
                    Longest(from + (across * ((i % 3) - 1)) + (along * ((i / 3) - 1))) is (double a, double b)
                    && !(best is (double c, double d) && d - c >= b - a)
                )
                    best = (a, b);
            }

            if (best is not (double, double) found)
                return null;
            (start, end) = found;
        }

        (start, end) = (first ? Foremost(from, way, start, end) : null) ?? Exact(from, way, start, end);
        return from + (way * ((start + end) / 2));

        (double, double)? Longest(Double3 origin)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            double step = _solid.Side / 2;
            (double, double)? longest = null;
            double most = 0;
            double? begun = null;
            for (double at = 0; at <= reach + step; at += step)
            {
                if (at <= reach && _solid.Holds(origin + (way * at)))
                {
                    begun ??= at;
                    continue;
                }

                if (begun is double entered && at - entered > most)
                    (longest, most) = ((entered, at - step), at - entered);
                if (first && most > _solid.Side)
                    break;
                begun = null;
            }

            return longest;
        }
    }

    /// <summary>
    /// The first closed thing on a way through the cubes, from the face that leads into it to the one that leads out, or null when
    /// the faces there close nothing: a finger may lie nearer before another than a cube is wide.
    /// </summary>
    private (double Start, double End)? Foremost(Double3 from, Double3 way, double start, double end)
    {
        (double inwards, double outwards) = (start - _solid.Side, end + _solid.Side);
        List<(double Far, bool Into)> met = [];
        foreach ((double far, bool into) in Crossings(from, way))
        {
            if (far >= inwards && far <= outwards)
                met.Add((far, into));
        }

        met.Sort();
        double begun = 0;
        int inside = 0;
        for (int i = 0; i < met.Count; i++)
        {
            (double far, bool into) = met[i];
            // Two triangles that share the edge met there count once.
            if (i > 0 && met[i - 1].Into == into && far - met[i - 1].Far < _height * 1e-6)
                continue;
            if (into && inside++ == 0)
                begun = far;
            if (into || inside == 0 || --inside > 0)
                continue;
            if (far - begun > _solid.Side / 2)
                return (begun, far);
        }

        return null;
    }

    /// <summary>
    /// The ends of a way through the cubes, put on the outermost faces there: pieces of a figure reach into each other, and a
    /// cube of the shell reaches out by less than itself.
    /// </summary>
    private (double Start, double End) Exact(Double3 from, Double3 way, double start, double end)
    {
        (double outwards, double inwards) = (_solid.Side, 2 * _solid.Side);
        (double first, double last) = (double.PositiveInfinity, double.NegativeInfinity);
        foreach ((double far, _) in Crossings(from, way))
        {
            if (far >= start - outwards && far <= start + inwards)
                first = Math.Min(first, far);
            if (far <= end + outwards && far >= end - inwards)
                last = Math.Max(last, far);
        }

        return first < last && double.IsFinite(first) && double.IsFinite(last) ? (first, last) : (start, end);
    }

    /// <summary>Where a line meets the mesh's triangles, in no order, and whether it goes in there.</summary>
    private List<(double Far, bool Into)> Crossings(Double3 from, Double3 way)
    {
        ReadOnlySpan<Vector3> points = _mesh.Points.Span;
        ReadOnlySpan<int> corners = _mesh.Corners.Span;
        List<(double, bool)> met = [];
        int at = 0;
        foreach (int size in _mesh.Sizes.Span)
        {
            for (int i = 1; i + 1 < size; i++)
            {
                if (
                    Crossing(
                        from,
                        way,
                        new(points[corners[at]]),
                        new(points[corners[at + i]]),
                        new(points[corners[at + i + 1]])
                    ) is
                    (double, bool) one
                )
                    met.Add(one);
            }

            at += size;
        }

        _cancellationToken.ThrowIfCancellationRequested();
        return met;
    }

    private static (double Far, bool Into)? Crossing(Double3 from, Double3 way, Double3 a, Double3 b, Double3 c)
    {
        (Double3 ab, Double3 ac) = (b - a, c - a);
        Double3 across = Double3.Cross(way, ac);
        double turn = Double3.Dot(ab, across);
        if (turn == 0)
            return null;
        Double3 off = from - a;
        double u = Double3.Dot(off, across) / turn;
        Double3 over = Double3.Cross(off, ab);
        double v = Double3.Dot(way, over) / turn;
        return u >= 0 && v >= 0 && u + v <= 1 ? (Double3.Dot(ac, over) / turn, turn > 0) : null;
    }

    private bool Near(Double3 at)
    {
        for (int i = 0; i < 27; i++)
        {
            if (_solid.Holds(at + (new Double3((i % 3) - 1, (i / 3 % 3) - 1, (i / 9) - 1) * _solid.Side)))
                return true;
        }

        return false;
    }
}
