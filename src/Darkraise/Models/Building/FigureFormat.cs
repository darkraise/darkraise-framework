using System.Diagnostics.CodeAnalysis;
using System.Text;
using Darkraise.Models.Comparing;
using Darkraise.Models.Painting;
using Darkraise.Models.Rigging;

namespace Darkraise.Models.Building;

/// <summary>
/// The parts file explained: an overview, and a page for each shape, modifier and layer of paint, for the views, the bones and the walk. The texts are written from the tables
/// <see cref="FigureFile"/> checks a file with.
/// </summary>
[Experimental("DRMODEL001")]
public static class FigureFormat
{
    private const int Width = 116;

    internal static readonly FormatKey Version = new("dlender", "1", "The version of the format. It has to be there.");
    internal static readonly FormatKey Name = new(
        "name",
        "a text",
        "The figure's name, which its files get; \"figure\" when missing."
    );
    internal static readonly FormatKey Views = new(
        "views",
        "an object, or the path of the file that holds it",
        "The reference pictures with their scale, as the look command prints them. With only metresPerDot and groundRow in it the figure is built without pictures and no outline is compared. The page views explains every key."
    );
    internal static readonly FormatKey Colours = new(
        "colours",
        """{ "skin": "#E8C09A", … }""",
        "Names for colours, for the parts to use."
    );
    internal static readonly FormatKey Paint = new(
        "paint",
        "{ … }, which may be empty",
        "With it the figure is painted: its colours go into one picture, the sheet, which the GLB brings along. Its own keys are below."
    );
    internal static readonly FormatKey Rig = new(
        "rig",
        """{ "hips": { "from": [x, y, r], "to": [x, y, r] }, … }""",
        "With it the figure has bones, and every part says by its own bones which of them it follows. The page rig explains it."
    );
    internal static readonly FormatKey Walk = new(
        "walk",
        "{ … }, which may be empty",
        "With it a figure that has bones walks: the GLB brings a clip along. The page walk explains it."
    );
    internal static readonly FormatKey Parts = new("parts", "[{ … }, …]", "The parts, in the order they are built.");

    internal static readonly FormatKey PartName = new(
        "name",
        "a text",
        "Its name, no two the same. End it in .L on the figure's own left and in .R on its right."
    );
    internal static readonly FormatKey PartShape = new(
        "shape",
        "a shape's name",
        "What it is made of. The shape brings its own keys."
    );
    internal static readonly FormatKey PartColour = new(
        "colour",
        "a name out of colours, or \"#RRGGBB\"",
        "Its colour; light grey when missing."
    );
    internal static readonly FormatKey PartModifiers = new(
        "modifiers",
        """[{ "kind": "thickness", "by": 2 }, …]""",
        "Changes made one after the other, each with its kind and that kind's keys."
    );
    internal static readonly FlagKey PartGuide = new(
        "guide",
        false,
        "Whether it is there only for other parts to lie on: it is left out of the figure, and built when asked for alone."
    );
    internal static readonly FormatKey PartPaintKey = new(
        "paint",
        """[{ "kind": "spot", "colour": "#E08070", … }, …]""",
        "Layers of paint over its colour, one after the other, at most 64, each with its kind and that kind's keys. Colours are mixed as they are typed. It needs the file's own paint, and so do detail and shade."
    );
    internal static readonly NumberKey PartDetail = new(
        "detail",
        0.1,
        10,
        1,
        "How many times its usual length it gets on the sheet: 2 makes a head twice as sharp, and leaves less room for the other parts."
    );
    internal static readonly NumberKey PartRough = new(
        "rough",
        0,
        1,
        0.62,
        "How dull it is: 1 has no gloss at all, at 0.3 it shines like silk. Colours are compared as the light shows them, and gloss makes a dark one paler than it was typed: 0.8 to 1 keeps dark hair and leather dark."
    );
    internal static readonly NumberKey PartOpacity = new(
        "opacity",
        0.01,
        1,
        1,
        "How much of what lies behind it hides: 0.4 is a veil."
    );
    internal static readonly FormatKey ModifierKindKey = new("kind", "a modifier's name", "Which modifier it is.");
    internal static readonly FormatKey LayerKindKey = new("kind", "a layer's name", "Which layer it is.");

    internal static readonly FormatKey[] FileKeys = [Version, Name, NamedValues.FileKey, Views, Colours, Paint, Rig, Walk, Parts];
    internal static readonly FormatKey[] PartKeys =
    [
        PartName,
        PartShape,
        PartColour,
        PartModifiers,
        PartGuide,
        PartPaintKey,
        PartDetail,
        ShadeSpec.PartKey,
        PartRough,
        PartOpacity,
        PartBones.Key,
    ];

    internal static readonly ShapeKind[] Shapes =
    [
        LoftShape.Kind,
        TubeShape.Kind,
        OutlinesShape.Kind,
        HairShape.Kind,
        MeltShape.Kind,
        GridShape.Kind,
    ];
    internal static readonly ModifierKind[] Modifiers =
    [
        BumpModifier.Kind,
        CreaseModifier.Kind,
        FoldsModifier.Kind,
        PleatsModifier.Kind,
        GathersModifier.Kind,
        LayModifier.Kind,
        ThicknessModifier.Kind,
        MirrorModifier.Kind,
    ];
    internal static readonly LayerKind[] Layers =
    [
        RampLayer.Kind,
        SpotLayer.Kind,
        StrandsLayer.Kind,
        LineLayer.Kind,
        PictureLayer.Kind,
        CreasesLayer.Kind,
        TableLayer.Kind,
    ];

    /// <summary>The named values, the reference pictures, the bones of the figure, how a part follows them, and how they walk.</summary>
    internal static readonly FormatPage[] Topics =
    [
        NamedValues.Page,
        ViewsPage.Page,
        RigSpec.Page,
        PartBones.Page,
        WalkSpec.Page,
    ];

    /// <summary>What figures have taught that concerns more than one shape or layer.</summary>
    internal static readonly string[] Advice =
    [
        "Measures in advice are for a figure of about 1300 dots; for a smaller one take them smaller by as much.",
        "Two skins that lie nearly on each other come through each other in teeth and dotted lines. A part that ends inside another ends well inside it, and one that lies on another stands a dot or more above it.",
        "A face is not round like an egg. Seen from 45 degrees the far eye goes behind the brow and the hair, unless the eye sockets are set back, with bump and by below 0, by about half a hundredth of the figure's height. No outline tells it: look at the picture from 45 degrees.",
        "A nose is a small bump with a thin line under its tip; a spot of dark there looks like a smudge. An ear is a tube with a hollow, a darker spot in it and a line along its fold.",
        "Paint what is large with ramp, spot and strands, and copy only the marks of the face with picture. Shade in the corners of hair and skin wants little strength, a third or less for the tight one, or it looks like cracks.",
        "The colour of a part is compared as the mean of all dots where it is seen, in the picture and in the figure. In a drawing with black lines the picture's mean is darker than its colour: paint the lines with line and the shadows with spot or ramp, and only then darken the part.",
        "When a part and its other side come out differently, keep the better one and mirror it.",
    ];

    /// <summary>A whole parts file: a doll of a head, a body, two arms and a skirt, 180 dots tall and without pictures.</summary>
    public const string Doll = """
        {
          "dlender": 1,
          "name": "doll",
          "views": { "metresPerDot": 0.01, "groundRow": 200 },
          "colours": { "skin": "#E8C09A", "cloth": "#5A78B8" },
          "parts": [
            { "name": "head", "shape": "loft", "colour": "skin", "steps": 14,
              "rows": { "20": [-3, 3, -3, 3], "28": [-15, 15, -15, 15], "44": [-20, 20, -19, 20],
                        "60": [-13, 13, -15, 13], "70": [-6, 6, -6, 7] } },
            { "name": "body", "shape": "loft", "colour": "cloth", "steps": 10,
              "rows": { "66": [-8, 8, -7, 8], "76": [-20, 20, -11, 12], "100": [-16, 16, -13, 11], "125": [-14, 14, -10, 11] } },
            { "name": "arm.L", "shape": "tube", "colour": "skin", "columns": 10,
              "path": [[12, 0, 78, 5], [29, 2, 92, 5], [36, 0, 116, 4], [38, -5, 134, 4], [39, -7, 140, 1]],
              "modifiers": [{ "kind": "mirror" }] },
            { "name": "skirt", "shape": "loft", "colour": "cloth", "columns": 32, "steps": 6, "lids": false,
              "rows": { "118": [-17, 17, -13, 14], "200": [-46, 46, -40, 44] },
              "modifiers": [{ "kind": "thickness", "by": 2 }] }
          ]
        }
        """;

    /// <summary>What there is a page for: the shapes, then the modifiers, then the layers of paint, then the named values, the views, the bones and the walk.</summary>
    public static IReadOnlyList<string> Names { get; } = [.. Pages.Select(page => page.Name)];

    /// <summary>What every parts file has in common, a list of the pages, and a whole small file.</summary>
    public static string Overview { get; } = WriteOverview();

    internal static IEnumerable<FormatPage> Pages =>
        [
            .. Shapes.Select(kind => kind.Page),
            .. Modifiers.Select(kind => kind.Page),
            .. Layers.Select(kind => kind.Page),
            .. Topics,
        ];

    /// <summary>The page of one shape, modifier or layer, of the views, of the bones or of the walk: what it is, its keys with their ranges, advice, and an example that builds.</summary>
    /// <param name="name">One of <see cref="Names"/>.</param>
    /// <returns>The page.</returns>
    /// <exception cref="ArgumentException">There is no such page; the message names the nearest.</exception>
    public static string Page(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        FormatPage page =
            Pages.FirstOrDefault(page => page.Name == name)
            ?? throw new ArgumentException($"there is no page '{name}'; the nearest is '{FileNode.Nearest(name, [.. Names])}'");
        (string what, string beside, string where) =
            page == NamedValues.Page ? ("a key of the file", " of named", "at the top of the file")
            : page == ViewsPage.Page ? ("a key of the file", "", "beside \"parts\"")
            : page == RigSpec.Page ? ("a key of the file", " of every bone", "beside \"parts\"")
            : page == WalkSpec.Page ? ("a key of the file", "", "beside \"rig\"")
            : page == PartBones.Page ? ("a key of a part", " of every blend", "in parts, with the bones of the page rig")
            : Shapes.Any(kind => kind.Page == page) ? ("a shape", ", beside those of every part", "in parts")
            : Layers.Any(kind => kind.Page == page) ? ("a layer of paint", ", beside kind", "in parts")
            : ("a modifier", ", beside kind", "in parts");
        var text = new StringBuilder();
        text.Append(page.Name).Append(" - ").Append(what).Append("\n\n");
        Wrap(text, page.Summary, "", "");
        text.Append("\nKeys").Append(beside).Append(":\n");
        Add(text, page.Keys);
        if (page.Inner.Count > 0)
        {
            text.Append('\n').Append(page.InnerTitle).Append(":\n");
            Add(text, page.Inner);
        }

        if (page.Advice.Count > 0)
        {
            text.Append("\nWhat figures have taught, in dots of one about 1300 dots tall:\n");
            AddAdvice(text, page.Advice);
        }

        text.Append("\nExample, as it stands ").Append(where).Append(":\n").Append(page.Example).Append('\n');
        return text.ToString();
    }

    private static string WriteOverview()
    {
        var text = new StringBuilder(
            """
            The parts file: JSON that describes a figure as parts, each a shape with a few numbers and modifiers.

            Measures are typed as they are read off the pictures, in dots:
              x  from the figure's middle, towards its own left (right in the front picture)
              y  from its middle towards its back; the front is below 0
              r  the picture's row, downwards
            Widths come from the front and back pictures, depths from the side pictures, rows from any.
            Angles go round the figure: 0 is the front, 90 its own left side, 180 its back, 270 its right side.
            The pictures are drawn from "distance" dots away, level with "eyeRow". So what is nearer to the viewer than the
            figure's middle looks larger there, and lower when it is below eyeRow: a toe at y -100 and r 1370, seen from the
            front with eyeRow 700 and distance 8000, is drawn 8 rows lower, at 700 + 670 * 8000 / 7900. Type such a part that
            much smaller and higher. Soles then stand a little above groundRow, which is right. Above eyeRow it is the other way
            round: a brow is drawn higher than it was typed, so type it lower.
            Every part has to be closed: no open edge. Parts may stand in each other, and should where they meet.
            Triangles: a loft or a tube has about 2 x columns x its rows of faces, and thickness doubles that.

            The file's keys:

            """
        );
        Add(text, FileKeys);
        text.Append("\nThe keys of paint:\n");
        Add(text, PaintSpec.Keys);
        text.Append("\nThe keys of a part:\n");
        Add(text, PartKeys);
        text.Append("\nShapes, each with a page of its own:\n");
        AddPages(text, Shapes.Select(kind => kind.Page));
        text.Append("\nModifiers, each with a page of its own:\n");
        AddPages(text, Modifiers.Select(kind => kind.Page));
        text.Append("\nLayers of paint, each with a page of its own:\n");
        AddPages(text, Layers.Select(kind => kind.Page));
        text.Append("\nNames for values, the pictures, the bones and the walk, each with a page of its own:\n");
        AddPages(text, Topics);
        text.Append("\nWhat figures have taught; the pages say more:\n");
        AddAdvice(text, Advice);
        text.Append("\nA whole file:\n").Append(Doll).Append('\n');
        return text.ToString();
    }

    private static void AddPages(StringBuilder text, IEnumerable<FormatPage> pages)
    {
        foreach (FormatPage page in pages)
            Wrap(text, page.Summary, "  " + page.Name.PadRight(12), new string(' ', 14));
    }

    private static void AddAdvice(StringBuilder text, IEnumerable<string> advice)
    {
        foreach (string sentence in advice)
            Wrap(text, sentence, "  - ", "    ");
    }

    private static void Add(StringBuilder text, IEnumerable<FormatKey> keys)
    {
        foreach (FormatKey key in keys)
        {
            text.Append("  ").Append(key.Name.PadRight(Math.Max(12, key.Name.Length + 2))).Append(key.Value).Append('\n');
            string indent = new(' ', 14);
            Wrap(text, key.Text, indent, indent);
        }
    }

    /// <summary>Adds a text in lines of at most <see cref="Width"/> characters.</summary>
    private static void Wrap(StringBuilder text, string words, string first, string others)
    {
        var line = new StringBuilder(first);
        bool isEmpty = true;
        foreach (string word in words.Split(' '))
        {
            if (!isEmpty && line.Length + 1 + word.Length > Width)
            {
                text.Append(line).Append('\n');
                line.Clear().Append(others);
                isEmpty = true;
            }

            line.Append(isEmpty ? "" : " ").Append(word);
            isEmpty = false;
        }

        text.Append(line).Append('\n');
    }
}
