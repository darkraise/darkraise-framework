using Darkraise.Models.Building;
using Darkraise.Models.Comparing;
using Darkraise.Models.Rigging;

namespace Darkraise.Dlender;

/// <summary>What a figure has to hold, each with its number; <c>ok</c> of an answer is true when all of them are.</summary>
internal static class Gates
{
    /// <summary>Judges what was measured, each gate by the name the answer has for it.</summary>
    /// <param name="measured">The numbers.</param>
    /// <param name="bars">The bars.</param>
    /// <param name="isWhole">Whether it is a whole figure: no picture shows a piece alone, so a piece has no bar for outlines and colours.</param>
    public static Dictionary<string, FigureGate> Of(Measured measured, FigureBars bars, bool isWhole)
    {
        var gates = new Dictionary<string, FigureGate>
        {
            ["badEdges"] = FigureGate.AtMost(0, measured.Faults.BadEdges),
            ["triangles"] = FigureGate.AtMost(bars.Triangles, measured.Parts.Sum(part => part.Triangles)),
        };
        if (isWhole && measured.Comparison is OutlineComparison comparison)
            gates["outlineMean"] = FigureGate.MoreThan(bars.OutlineMean, comparison.Mean);
        if (measured.Colours is FigureColours colours)
            gates["colours"] = isWhole ? FigureGate.AtMost(bars.Colours, colours.Mean) : FigureGate.Told(colours.Mean);
        if (measured.Face is FaceColours face)
            gates["face"] = FigureGate.AtMost(bars.Face, face.Difference);
        if (measured.Motion is MotionFaults motion)
        {
            gates["tornEdges"] = FigureGate.AtMost(0, motion.TornEdges);
            gates["groundGap"] = FigureGate.AtMost(bars.GroundGap, motion.GroundGap * 1000);
            if (motion.Parts > 1)
                gates["pokingPercent"] = FigureGate.AtMost(bars.PokingPercent, motion.PokingShare * 100);
        }

        return gates;
    }
}
