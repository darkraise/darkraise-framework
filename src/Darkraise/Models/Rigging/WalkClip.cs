using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Models.Building;
using Darkraise.Models.Editing;

namespace Darkraise.Models.Rigging;

/// <summary>Lets a rigged figure walk on the spot, as its file says.</summary>
[Experimental("DRMODEL001")]
public static class WalkClip
{
    /// <summary>The frames of one cycle, of two steps. The clip has a key for each, and one more like the first.</summary>
    public const int Frames = 32;

    /// <summary>The frames in a second.</summary>
    public const int FramesPerSecond = 30;

    /// <summary>The points moved at one time, in all frames together, so that a huge figure does not take the memory.</summary>
    private const int PointsAtOnce = 4_000_000;

    /// <summary>How far the body goes to each side, as a share of the figure's height.</summary>
    private const double Sway = 0.006;

    /// <summary>What hangs follows its parent so many frames late.</summary>
    private const int Late = 2;

    // Over a cycle in tenths, beginning when the heel comes down: how far the thigh is to the front, the knee is bent and
    // the toes are up, in degrees, for a brisk walk.
    private static readonly double[] Thigh = [28, 25, 16, 6, -4, -11, -8, 8, 22, 29];
    private static readonly double[] Knee = [5, 14, 14, 9, 6, 11, 34, 56, 48, 21];
    private static readonly double[] Toes = [0, -4, 3, 7, 10, 6, -10, -6, 0, 2];

    /// <summary>Gives a figure its walk.</summary>
    /// <param name="file">The file the figure was built from; it has a <c>walk</c>.</param>
    /// <param name="figure">The figure with its bones, which <see cref="FigureRig.Bind"/> gave it.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The figure whose model has the clip <c>walk</c>. In every frame its lowest point stands on the ground.</returns>
    /// <exception cref="ArgumentException">The file has no walk, or the figure no bones.</exception>
    public static BuiltFigure Make(FigureFile file, BuiltFigure figure, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(figure);
        if (file.Walk is not WalkSpec walk)
            throw new ArgumentException("the file has no walk", nameof(file));
        if (figure.Bones.Count == 0)
            throw new ArgumentException("the figure has no bones yet", nameof(figure));

        RigSpec rig = file.Rig!;
        var turns = new Quaternion[rig.Bones.Count][];
        var world = new Quaternion[rig.Bones.Count][];
        for (int b = 0; b < turns.Length; b++)
        {
            BoneSpec bone = rig.Bones[b];
            Quaternion[]? parent = bone.Parent < 0 ? null : world[bone.Parent];
            turns[b] = new Quaternion[Frames];
            world[b] = new Quaternion[Frames];
            for (int f = 0; f < Frames; f++)
            {
                Quaternion turn = TurnOf(walk, bone, rig, (double)f / Frames);
                if (parent is not null && bone.Hang > 0)
                    turn *= Quaternion.Slerp(
                        Quaternion.Identity,
                        Quaternion.Conjugate(parent[(f + Late) % Frames]),
                        (float)bone.Hang
                    );
                turns[b][f] = Quaternion.Normalize(turn);
                world[b][f] = parent is null ? turns[b][f] : Quaternion.Normalize(parent[f] * turns[b][f]);
            }
        }

        float[] times = [.. Enumerable.Range(0, Frames + 1).Select(f => (float)f / FramesPerSecond)];
        List<AnimationChannel> channels =
        [
            .. Enumerable
                .Range(0, turns.Length)
                .Where(b => turns[b].Any(turn => turn != Quaternion.Identity))
                .Select(b => new AnimationChannel
                {
                    Node = figure.Bones[b].Node,
                    Path = AnimationPath.Rotation,
                    Interpolation = AnimationInterpolation.Linear,
                    Times = times,
                    Values = Rotations(turns[b]),
                }),
        ];

        // The body goes to the side it stands on, and down until something of it touches the ground.
        var skin = new MovingSkin(figure.Model, cancellationToken);
        var (low, high) = Heights(skin, skin.Rest);
        var turning = new ModelAnimation { Channels = channels };
        var ways = new Vector3[Frames];
        int atOnce = Math.Clamp(PointsAtOnce / Math.Max(skin.PartOf.Length, 1), 1, Environment.ProcessorCount);
        Parallel.For(
            0,
            Frames,
            new ParallelOptions { CancellationToken = cancellationToken, MaxDegreeOfParallelism = atOnce },
            f =>
            {
                double aside = Sway * (high - low) * Math.Sin(Math.Tau * f / Frames);
                ways[f] = new Vector3((float)aside, -Heights(skin, skin.At(turning, times[f])).Low, 0);
            }
        );
        int hips = figure.Bones[rig.NumberOf("hips")].Node;
        Vector3 stands = figure.Model.Nodes[hips].Rest!.Value.Translation;
        channels.Add(
            new AnimationChannel
            {
                Node = hips,
                Path = AnimationPath.Translation,
                Interpolation = AnimationInterpolation.Linear,
                Times = times,
                Values = Enumerable
                    .Range(0, Frames + 1)
                    .Select(f => stands + ways[f % Frames])
                    .SelectMany(at => new[] { at.X, at.Y, at.Z })
                    .ToArray(),
            }
        );
        return figure with
        {
            Model = new ModelEdit(figure.Model)
            {
                Animations = [new ModelAnimation { Name = "walk", Channels = channels }],
            }.Build(),
        };
    }

    /// <summary>How a bone turns in its joint, about the axes of the figure as it stands at rest, on top of its parent.</summary>
    /// <param name="walk">How the figure walks.</param>
    /// <param name="bone">The bone.</param>
    /// <param name="rig">All bones.</param>
    /// <param name="at">The place in the cycle, from 0 to 1: the own left heel comes down at 0, the right one at a half.</param>
    private static Quaternion TurnOf(WalkSpec walk, BoneSpec bone, RigSpec rig, double at)
    {
        (double sin, double cos) = Math.SinCos(Math.Tau * at);
        if (bone.Ring is RingPlace ring)
            return bone.Parent >= 0 && rig.Bones[bone.Parent].Name == "hips" ? Pushed(walk, ring, at) : Quaternion.Identity;

        bool isRight = RigSpec.OtherSide(bone.Name) is string other && other != bone.Name && bone.Name[^1] == 'R';
        double side = isRight ? -1 : 1;
        double own = isRight ? at + 0.5 : at;
        double swing = -walk.Arms * cos * side;
        return (isRight ? RigSpec.OtherSide(bone.Name) : bone.Name) switch
        {
            "hips" => Lean(2.2 * sin) * Turn(-4 * cos),
            "spine" => Forward(1.5) * Turn(3 * cos) * Lean(-1.6 * sin),
            "chest" => Lean(-1.2 * sin) * Turn(5 * cos),
            "neck" => Turn(-2 * cos),
            "head" => Forward(-1 + (0.8 * Math.Cos(2 * Math.Tau * at))) * Turn(-2 * cos),
            // A shoulder goes a little to the front with its arm.
            "shoulder.L" => Turn(-0.06 * swing * side),
            "upper.L" => Lean(walk.Down * side) * Forward(-swing),
            // The elbow bends more while its arm goes to the front.
            "lower.L" => Forward(-walk.Elbow * (1 - (0.55 * cos * side))),
            "hand.L" => Forward(-3 + (4 * Math.Cos((Math.Tau * at) - 0.6) * side)),
            "thigh.L" => Forward(-ThighOf(walk, own)),
            "shin.L" => Forward((walk.Step * Smooth(Knee, own)) + walk.Knee),
            "foot.L" => Forward(-walk.Step * Smooth(Toes, own)),
            _ => Quaternion.Identity,
        };
    }

    private static double ThighOf(WalkSpec walk, double at) => walk.Step * Smooth(Thigh, at);

    /// <summary>A bone of a skirt goes outwards as far as the thigh on its side pushes it, and swings a little.</summary>
    private static Quaternion Pushed(WalkSpec walk, RingPlace ring, double at)
    {
        (double sin, double cos) = Math.SinCos(Math.Tau * ring.Turn);
        double push = 0;
        for (int side = 1; side >= -1; side -= 2)
        {
            double near = Math.Abs(sin) > 0.1 ? 0.5 + (0.5 * side * sin) : 0.5;
            push = Math.Max(push, ThighOf(walk, side > 0 ? at : at + 0.5) * cos * (0.35 + (0.65 * near)));
        }

        double swing = 2.5 * walk.Step * Math.Sin(2 * Math.Tau * (at + ring.Turn));
        // About the axis that lies across its way outwards, so that what hangs below goes outwards.
        return Quaternion.CreateFromAxisAngle(new Vector3((float)-cos, 0, (float)sin), Radians((0.8 * push) + swing));
    }

    /// <summary>Turns about the axis to the own left: what hangs below goes to the back, what stands above to the front.</summary>
    private static Quaternion Forward(double degrees) => Quaternion.CreateFromAxisAngle(Vector3.UnitX, Radians(degrees));

    /// <summary>Turns about the axis to the back: what hangs below goes to the own right.</summary>
    private static Quaternion Lean(double degrees) => Quaternion.CreateFromAxisAngle(-Vector3.UnitZ, Radians(degrees));

    /// <summary>Turns about the upright axis, to the own left.</summary>
    private static Quaternion Turn(double degrees) => Quaternion.CreateFromAxisAngle(Vector3.UnitY, Radians(degrees));

    private static float Radians(double degrees) => (float)(degrees * Math.PI / 180);

    /// <summary>A soft way through values that stand at even places of a cycle and begin anew.</summary>
    private static double Smooth(double[] values, double at)
    {
        double place = (at - Math.Floor(at)) * values.Length;
        int i = (int)place;
        double t = place - i;
        (double a, double b, double c, double d) = (Of(i - 1), Of(i), Of(i + 1), Of(i + 2));
        return 0.5
            * ((2 * b) + ((c - a) * t) + (((2 * a) - (5 * b) + (4 * c) - d) * t * t) + (((3 * b) - a - (3 * c) + d) * t * t * t));

        double Of(int n) => values[(n + values.Length) % values.Length];
    }

    /// <summary>The turns as keys, the first once more at the end, each written so that the way to the next is the short one.</summary>
    private static float[] Rotations(Quaternion[] turns)
    {
        var values = new float[(Frames + 1) * 4];
        Quaternion before = turns[0];
        for (int f = 0; f <= Frames; f++)
        {
            Quaternion turn = turns[f % Frames];
            if (Quaternion.Dot(before, turn) < 0)
                turn = -turn;
            (values[4 * f], values[(4 * f) + 1], values[(4 * f) + 2], values[(4 * f) + 3]) = (turn.X, turn.Y, turn.Z, turn.W);
            before = turn;
        }

        return values;
    }

    private static (float Low, float High) Heights(MovingSkin skin, SkinPose pose)
    {
        (float low, float high) = (float.MaxValue, float.MinValue);
        for (int i = 0; i < pose.Positions.Length; i++)
            if (skin.IsDrawn[i])
                (low, high) = (Math.Min(low, pose.Positions[i].Y), Math.Max(high, pose.Positions[i].Y));
        return (low, high);
    }
}
