namespace Darkraise.Imaging.Codecs;

/// <summary>
/// The timing of an animated image: how often it plays and how long each frame shows. An <see cref="ImageInfo"/> whose
/// <see cref="ImageInfo.Animation"/> is null and whose <see cref="ImageInfo.FrameCount"/> is null is one whose
/// animation is not known without decoding.
/// </summary>
public sealed record AnimationInfo
{
    /// <summary>Creates an empty description, filled in with an object initializer.</summary>
    public AnimationInfo() { }

    /// <summary>The number of times the animation plays; 0 plays forever.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public required int LoopCount
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            field = value;
        }
    }

    /// <summary>The frame delays: frame i's delay at index i, copied when set.</summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public required IReadOnlyList<TimeSpan> FrameDelays
    {
        get;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            field = [.. value];
        }
    }

    /// <summary>Whether <paramref name="other"/> has the same loop count and the same delays in the same order.</summary>
    /// <param name="other">The value to compare with.</param>
    /// <returns>True when both describe the same timing.</returns>
    public bool Equals(AnimationInfo? other) =>
        other is not null && LoopCount == other.LoopCount && FrameDelays.SequenceEqual(other.FrameDelays);

    /// <summary>A hash over the loop count and every delay, consistent with <see cref="Equals(AnimationInfo?)"/>.</summary>
    /// <returns>The hash code.</returns>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(LoopCount);
        hash.Add(FrameDelays.Count);
        foreach (var delay in FrameDelays)
            hash.Add(delay);
        return hash.ToHashCode();
    }

    // APNG's fcTL delay: a denominator of 0 means 100, rounded to the nearest tick. apng_reference.c mirrors it.
    internal static long TicksFrom(ushort num, ushort den)
    {
        long d = den == 0 ? 100 : den;
        return (num * 10_000_000L + d / 2) / d;
    }
}
