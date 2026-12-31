using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Models.Building;

/// <summary>The page of the reference pictures. <see cref="Comparing.ReferenceSet"/> reads the keys; a test holds the two together.</summary>
[Experimental("DRMODEL001")]
internal static class ViewsPage
{
    public static readonly FormatPage Page = new(
        "views",
        "The reference pictures: the scale they all share, and for each its file, its side and what in it does not count. They stand in the parts file, or in a file of their own whose path stands there instead; the paths of the pictures start at the file that names them. All have the same scale and the same rows, so every picture shows the figure equally large and with its feet at the same row.",
        [
            new("metresPerDot", "a number, 0.000001 to 10", "The length of one dot, a pixel of the pictures, in metres."),
            new(
                "groundRow",
                "a row",
                "The row the figure stands on. A picture that ends above it, as a bust does, is not compared below its end."
            ),
            new(
                "distance",
                "a number, 100 to 10000000; 8000 when missing",
                "How far the viewer stands from the figure's middle, in dots. A great one, such as 1000000, is a drawing in which nothing looks larger for being near."
            ),
            new(
                "eyeRow",
                "a row; half the height of the first picture when missing",
                "The row that is seen level: what lies above it is seen from below, what lies below it from above."
            ),
            new(
                "front",
                """{ "picture": "front.png", "centre": 400, … }""",
                "One view, with the keys below. The others are left, back and right, or have any name and then need their turn; up to 16. Without any, metresPerDot and groundRow have to stand alone, and nothing is compared."
            ),
        ],
        """
        "views": {
          "metresPerDot": 0.01, "groundRow": 200, "distance": 1200, "eyeRow": 100,
          "front": { "picture": "front.png", "centre": 100, "leaveOut": [[[142, 120], [160, 120], [160, 150], [142, 150]]] },
          "left": { "picture": "left.png", "centre": 98.5, "fill": [[[96, 30], [104, 30], [100, 41]]], "cut": [[[60, 196], [140, 196], [140, 210], [60, 210]]] },
          "half left": { "picture": "half-left.png", "centre": 99, "turn": 45 } }
        """
    )
    {
        InnerTitle = "Keys of a view",
        Inner =
        [
            new(
                "picture",
                "a path",
                "Its picture: one figure, upright, before an even ground or on nothing. What is transparent is no figure; of any other picture the ground is worked out from its border."
            ),
            new(
                "centre",
                "a column",
                "The column of the figure's middle, x 0 in a front or back view and y 0 in one from the side. All views turn round this one line."
            ),
            new(
                "turn",
                "degrees, -360 to 360",
                "How far the viewer has walked round the figure: 0 is the front, 90 its own left side, 180 its back, 270 its right side. front, left, back and right have theirs when it is missing."
            ),
            new(
                "fill",
                "[[[column, row], …], …]",
                "Areas that belong to the figure although the cut-out missed them: polygons of three points or more, in columns and rows of the picture."
            ),
            new(
                "cut",
                "like fill",
                "Areas the cut-out took that are no figure, such as a shadow on the ground. Where both lie, cut counts."
            ),
            new(
                "leaveOut",
                "like fill",
                "Areas that are not compared, on the figure and beside it: a place where the pictures contradict each other, or a thing the figure is not to have. They may reach beyond the picture."
            ),
        ],
        Advice =
        [
            "Let look write the block and correct it by eye: scale, ground and middles are measured there. From the side it takes the middle of the outline, which is not the figure's when something reaches far out to one side.",
            "Two opposite pictures are mirror images of each other. What look tells under disagreements no figure can meet: leave the place out in the picture that is wrong.",
            "A drawing often shows the feet a little from above and all else level. Soles that stand flat on the ground then miss the outline by some rows, and that is right: do not bend them to it.",
            "Settle all of this before the first round. After a change here a round is held only against later ones, not against those before it.",
        ],
    };
}
