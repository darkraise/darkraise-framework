using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Models.Building;

/// <summary>One number of a figure beside what it may be. Without a bar it is told only, and always holds.</summary>
/// <param name="Ok">Whether it holds; judged before <paramref name="Is"/> was rounded.</param>
/// <param name="Is">The number.</param>
[Experimental("DRMODEL001")]
public sealed record FigureGate(bool Ok, double Is)
{
    /// <summary>The most it may be, or null.</summary>
    public double? Most { get; init; }

    /// <summary>What it has to be more than, or null.</summary>
    public double? Over { get; init; }

    /// <summary>A number that may be as high as <paramref name="most"/>.</summary>
    /// <param name="most">The bar.</param>
    /// <param name="number">The number.</param>
    public static FigureGate AtMost(double most, double number) => new(number <= most, Math.Round(number, 3)) { Most = most };

    /// <summary>A number that has to be higher than <paramref name="bar"/>.</summary>
    /// <param name="bar">The bar.</param>
    /// <param name="number">The number.</param>
    public static FigureGate MoreThan(double bar, double number) => new(number > bar, Math.Round(number, 2)) { Over = bar };

    /// <summary>A number without a bar.</summary>
    /// <param name="number">The number.</param>
    public static FigureGate Told(double number) => new(true, Math.Round(number, 3));
}
