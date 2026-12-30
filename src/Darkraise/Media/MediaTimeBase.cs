namespace Darkraise.Media;

/// <summary>A unit of time, as a part of a second.</summary>
/// <param name="Numerator">The seconds of <paramref name="Denominator"/> units.</param>
/// <param name="Denominator">How many units there are in <paramref name="Numerator"/> seconds.</param>
public readonly record struct MediaTimeBase(int Numerator, int Denominator)
{
    /// <summary>A unit of which a second has a number.</summary>
    public static MediaTimeBase PerSecond(int units) => new(1, units);

    /// <summary>Tells a time in this unit as a time span, to the nearest tick.</summary>
    public TimeSpan ToTimeSpan(long time) => new(Scale(time, this, new MediaTimeBase(1, (int)TimeSpan.TicksPerSecond)));

    /// <summary>Tells a time span in this unit, to the nearest one.</summary>
    public long FromTimeSpan(TimeSpan time) => Scale(time.Ticks, new MediaTimeBase(1, (int)TimeSpan.TicksPerSecond), this);

    /// <summary>Gives the last time in this unit that <see cref="ToTimeSpan"/> does not put behind another.</summary>
    internal long LastUntil(TimeSpan time)
    {
        // The nearest and the one before it hold it, but many times of a fine unit can be one tick.
        long low = FromTimeSpan(time) - 1,
            high = time == TimeSpan.MaxValue ? low + 1 : FromTimeSpan(time + new TimeSpan(1));
        while (low < high)
        {
            long middle = high - (high - low) / 2;
            if (ToTimeSpan(middle) <= time)
                low = middle;
            else
                high = middle - 1;
        }

        return low;
    }

    /// <summary>Tells a time of one unit in another, to the nearest one.</summary>
    public static long Scale(long time, MediaTimeBase from, MediaTimeBase to)
    {
        if (from == to)
            return time;
        Int128 over = (Int128)time * from.Numerator * to.Denominator,
            under = (Int128)from.Denominator * to.Numerator;
        if (under == 0)
            return 0;
        // Halves go up, so that what is a fixed time apart stays so.
        Int128 twice = 2 * over + under,
            result = twice / (2 * under);
        if (twice < 0 && twice % (2 * under) != 0)
            result--;
        return (long)Int128.Clamp(result, long.MinValue, long.MaxValue);
    }

    /// <summary>Compares times of two units.</summary>
    internal static int Compare(long one, MediaTimeBase oneBase, long other, MediaTimeBase otherBase) =>
        ((Int128)one * oneBase.Numerator * otherBase.Denominator).CompareTo(
            (Int128)other * otherBase.Numerator * oneBase.Denominator
        );
}
