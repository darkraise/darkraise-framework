using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Models.Building;

/// <summary>Random numbers by a seed (SplitMix64): the same ones on every system and in every version.</summary>
[Experimental("DRMODEL001")]
internal sealed class Dice(int seed)
{
    /// <summary>The largest seed.</summary>
    public const int MostSeed = 1_000_000;

    public static readonly CountKey Seed = new(
        "seed",
        0,
        MostSeed,
        "1",
        "Another number gives another irregular pattern; the same number always gives the same one."
    );

    private ulong _state = (ulong)seed;

    /// <summary>The next number, from -1 up to 1.</summary>
    public double Next()
    {
        _state += 0x9E3779B97F4A7C15;
        ulong mixed = (_state ^ (_state >> 30)) * 0xBF58476D1CE4E5B9;
        mixed = (mixed ^ (mixed >> 27)) * 0x94D049BB133111EB;
        mixed ^= mixed >> 31;
        return ((mixed >> 11) * (2.0 / (1UL << 53))) - 1;
    }

    /// <summary>As many of the next numbers.</summary>
    public double[] Next(int count)
    {
        var numbers = new double[count];
        for (int i = 0; i < count; i++)
            numbers[i] = Next();
        return numbers;
    }
}
