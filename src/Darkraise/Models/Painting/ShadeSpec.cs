using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Models.Building;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Painting;

/// <summary>The soft dark in the corners of a figure: a wide one and a tight one, each of which may be missing.</summary>
[Experimental("DRMODEL001")]
internal readonly record struct ShadeSpec(ShadeSpec.Tint Wide, ShadeSpec.Tint Tight)
{
    private const double FarthestReach = 200;

    private static readonly FormatKey WideKey = new("wide", "", "");
    private static readonly FormatKey TightKey = new("tight", "", "");

    /// <summary>The key of the whole figure.</summary>
    public static readonly FormatKey Key = new(
        "shade",
        """{ "wide": ["#D8B0A0", 1], "tight": ["#D8B0A0", 0.5] }""",
        "Soft dark where parts come close to each other or a shape bends in, over all paint: a colour that what lies there is multiplied with, so a pale one, and its strength, 0 to 1. The wide one looks 26 dots far, the tight one 7; a third number behind the strength is another reach, up to 200, for pictures that are much smaller or larger than 1300 dots. What is left out is not there. A part built alone has the shade of itself alone."
    );

    /// <summary>The key of a part.</summary>
    public static readonly FormatKey PartKey = new(
        "shade",
        """{ "wide": ["#B0B8D8", 1] }""",
        "Its own corner shade, written as shade in the file's paint: what is given here counts instead of the one there; with a strength of 0 there is none. Skin beside hair or a collar soon turns orange or grey: give it a paler one."
    );

    /// <summary>Whether nothing gets darker by it.</summary>
    public bool IsNone => Wide.Strength <= 0 && Tight.Strength <= 0;

    /// <summary>Reads it.</summary>
    /// <param name="node">What the key holds.</param>
    /// <param name="colourOf">Reads a colour, red, green and blue from 0 to 1.</param>
    /// <param name="usual">What holds for the one that is not given.</param>
    public static ShadeSpec Read(FileNode node, Func<FileNode, Vector3> colourOf, ShadeSpec usual)
    {
        node.Allow(WideKey.Name, TightKey.Name);
        return new ShadeSpec(ReadTint(WideKey, 26) ?? usual.Wide, ReadTint(TightKey, 7) ?? usual.Tight);

        Tint? ReadTint(FormatKey key, double reach)
        {
            if (key.Find(node) is not FileNode list)
                return null;
            FileNode[] items = list.Items(3, 2);
            return new Tint(
                colourOf(items[0]),
                items[1].Number(0, 1),
                items.Length > 2 ? items[2].Number(0.1, FarthestReach) : reach
            );
        }
    }

    /// <summary>The same with its reaches in another measure.</summary>
    public ShadeSpec In(double lengthOfOne) =>
        new(Wide with { Reach = Wide.Reach * lengthOfOne }, Tight with { Reach = Tight.Reach * lengthOfOne });

    /// <summary>One of the two.</summary>
    /// <param name="Colour">What a place all shut in is multiplied with, red, green and blue from 0 to 1.</param>
    /// <param name="Strength">How much of that is done, from 0 to 1.</param>
    /// <param name="Reach">How far away something may be to take light.</param>
    public readonly record struct Tint(Vector3 Colour, double Strength, double Reach);
}
