using System.Numerics;

namespace Darkraise.Models.Inspection;

/// <summary>
/// The faults in the stored keys of a clip. They are read from the raw keys and not from a pose, because
/// <see cref="ModelPose"/> always turns the shorter way round and so hides a key with the wrong sign, which an engine
/// or a modelling program that blends the four numbers one by one shows as a whole turn.
/// </summary>
/// <param name="NotFinite">Key times and values that are not finite, and values that are missing.</param>
/// <param name="TimesNotGrowing">Keys that are not later than the key before.</param>
/// <param name="BadLength">Turns whose four numbers have a length more than 0.01 away from 1.</param>
/// <param name="Flipped">
/// Turns that stand on the other side of the key before (the product of the two is below 0): the same turn with the
/// wrong sign. Keys that are not blended (<see cref="AnimationInterpolation.Step"/>) do not count.
/// </param>
/// <param name="LargestHalfway">
/// How far the clip jumps, in degrees: the largest turn away from the middle between a 120th of a second before and a
/// 120th after, at any key and any 120th of a second. Smooth motion has about 1, one wrong key many.
/// </param>
/// <param name="Node">
/// Where: the node of the first key that is wrong, or that of <paramref name="LargestHalfway"/> when none is; null
/// when the clip turns nothing.
/// </param>
public sealed record KeyFacts(int NotFinite, int TimesNotGrowing, int BadLength, int Flipped, double LargestHalfway, string? Node)
{
    private const double HalfStep = 1.0 / 120;
    private const int MostMoments = 20_000;

    /// <summary>When: the time of the key or the moment that <see cref="Node"/> names, in seconds.</summary>
    public double At { get; init; }

    /// <summary>Reads every key of a clip.</summary>
    /// <param name="model">The model that the clip moves.</param>
    /// <param name="clip">The clip as the reader gave it.</param>
    /// <returns>The facts.</returns>
    public static KeyFacts Of(Model model, ModelAnimation clip)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(clip);
        int notFinite = 0;
        int notGrowing = 0;
        int badLength = 0;
        int flipped = 0;
        (int Node, double At)? wrong = null;
        (double Degrees, int Node, double At) jump = (0, -1, 0);
        foreach (AnimationChannel channel in clip.Channels)
        {
            ReadOnlySpan<float> times = channel.Times.Span;
            ReadOnlySpan<float> values = channel.Values.Span;
            int width = ClipSampling.Width(model, channel);
            int perKey = ClipSampling.PerKey(channel, width);
            int before = notFinite + notGrowing;
            int badBefore = badLength;
            for (int k = 0; k < times.Length; k++)
            {
                if (!float.IsFinite(times[k]))
                    Count(ref notFinite, channel, 0);
                else if (k > 0 && times[k] <= times[k - 1])
                    Count(ref notGrowing, channel, times[k]);
            }

            for (int k = 0; k < times.Length; k++)
            {
                for (int c = 0; c < perKey; c++)
                {
                    long at = ((long)k * perKey) + c;
                    if (at >= values.Length || !float.IsFinite(values[(int)at]))
                        Count(ref notFinite, channel, times[k]);
                }
            }

            if (times.IsEmpty || channel.Path != AnimationPath.Rotation || notFinite + notGrowing != before)
                continue;
            int offset = perKey == width ? 0 : width;
            for (int k = 0; k < times.Length; k++)
            {
                Quaternion turn = ClipSampling.Key(values, (k * perKey) + offset);
                if (Math.Abs(turn.Length() - 1) > 0.01)
                    Count(ref badLength, channel, times[k]);
                if (
                    k > 0
                    && channel.Interpolation != AnimationInterpolation.Step
                    && Quaternion.Dot(turn, ClipSampling.Key(values, ((k - 1) * perKey) + offset)) < 0
                )
                    Count(ref flipped, channel, times[k]);
            }

            if (badLength == badBefore && channel.Interpolation != AnimationInterpolation.Step)
                Halfway(channel, ref jump);
        }

        int node = wrong?.Node ?? jump.Node;
        return new KeyFacts(
            notFinite,
            notGrowing,
            badLength,
            flipped,
            jump.Degrees,
            node < 0 && wrong is null ? null : Numbers.NameOf(model, node)
        )
        {
            At = wrong?.At ?? jump.At,
        };

        void Count(ref int kind, AnimationChannel channel, float time)
        {
            kind++;
            wrong ??= (channel.Node, float.IsFinite(time) ? time : 0);
        }
    }

    private static void Halfway(AnimationChannel channel, ref (double Degrees, int Node, double At) jump)
    {
        ReadOnlySpan<float> times = channel.Times.Span;
        double from = times[0];
        double to = times[^1];
        if (jump.Node < 0)
            jump = (0, channel.Node, from);
        int steps = (int)Math.Min((to - from) / HalfStep, MostMoments);
        for (int i = 1; i < steps; i++)
            Look(from + (i * HalfStep), ref jump);
        // A single wrong key may stand between two of these moments.
        for (int k = 1; k < times.Length - 1; k++)
            Look(times[k], ref jump);

        void Look(double at, ref (double Degrees, int Node, double At) jump)
        {
            if (at - HalfStep < from - 1e-6 || at + HalfStep > to + 1e-6)
                return;
            Quaternion middle = Quaternion.Slerp(
                ClipSampling.RotationAt(channel, at - HalfStep),
                ClipSampling.RotationAt(channel, at + HalfStep),
                0.5f
            );
            double degrees = Numbers.TurnBetween(middle, ClipSampling.RotationAt(channel, at)).Length();
            if (degrees > jump.Degrees)
                jump = (degrees, channel.Node, at);
        }
    }
}
