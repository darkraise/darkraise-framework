using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Models.Building;

/// <summary>
/// What a figure has to hold to count as done, so that every program that builds figures means the same by it.
/// <c>dlender</c> judges by <see cref="Default"/>.
/// </summary>
[Experimental("DRMODEL001")]
public sealed record FigureBars
{
    /// <summary>The usual bars.</summary>
    public static FigureBars Default { get; } = new();

    /// <summary>What the mean of the outlines has to be more than, in percent: above it a figure looks the same as its pictures.</summary>
    public double OutlineMean { get; init; } = 95;

    /// <summary>The most triangles.</summary>
    public int Triangles { get; init; } = 40_000;

    /// <summary>The most <see cref="Comparing.FigureColours.Mean"/>: two figures made by hand with care stay under it.</summary>
    public double Colours { get; init; } = 8;

    /// <summary>The most <see cref="Comparing.FaceColours.Difference"/>: a face without its eyes has more than twice as much.</summary>
    public double Face { get; init; } = 25;

    /// <summary>For a figure that is to be said, not pasted: the most triangles from raw points, in percent.</summary>
    public double RawPercent { get; init; } = 5;

    /// <summary>The same: the most numbers typed for the shape of one part.</summary>
    public int PartNumbers { get; init; } = 300;

    /// <summary>The same: the most numbers typed for all shapes.</summary>
    public int FileNumbers { get; init; } = 4_000;

    /// <summary>The same: the most of the surface whose colours were copied, <see cref="Painting.PaintedSheet.CopiedShare"/>, in percent.</summary>
    public double CopiedPercent { get; init; } = 5;

    /// <summary>The same: the most numbers typed for paint, rig and walk together.</summary>
    public int PaintRigNumbers { get; init; } = 1_000;
}
