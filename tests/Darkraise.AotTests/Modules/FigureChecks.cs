using System.Numerics;
using System.Text;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Building;
using Darkraise.Models.Comparing;
using Darkraise.Models.Gltf;
using Darkraise.Models.Painting;
using Darkraise.Models.Rigging;

namespace Darkraise.AotTests.Modules;

/// <summary>The figure tools of <c>Models/Building</c> and <c>Models/Comparing</c>, on made-up figures.</summary>
internal static class FigureChecks
{
    // One part for each kind of work: rows, a melt, pleats with a thickness, a tube laid on a loft, a mirror.
    private const string Figure = """
        {
          "dlender": 1, "name": "figure",
          "views": { "metresPerDot": 0.01, "groundRow": 200 },
          "parts": [
            { "name": "body", "shape": "loft", "steps": 10,
              "rows": { "66": [-8, 8, -7, 8], "76": [-20, 20, -11, 12], "125": [-14, 14, -10, 11] } },
            { "name": "hand.L", "shape": "melt", "size": 1, "triangles": 300, "pieces": [
                { "shape": "tube", "columns": 12, "path": [[40, 0, 110, 5, 3], [42, 0, 124, 7, 3], [42, 0, 134, 6, 2.5]] },
                { "shape": "tube", "path": [[42, 0, 132, 2], [42, 0, 151, 1.5]] } ],
              "modifiers": [{ "kind": "mirror" }] },
            { "name": "strap", "shape": "tube", "on": ["body"], "from": "front", "path": [[-8, 0, 80, 1.5], [8, 0, 115, 1.5]] },
            { "name": "skirt", "shape": "loft", "lids": false, "columns": 128, "steps": 5,
              "rows": { "118": [-17, 17, -13, 14], "160": [-46, 46, -40, 44] },
              "modifiers": [{ "kind": "pleats", "count": 16, "depth": 7 }, { "kind": "thickness", "by": 1 }] }
          ]
        }
        """;

    // A body, an arm and a leg on the bones a walk needs, with one layer of each kind that needs no picture.
    private const string Walker = """
        {
          "dlender": 1, "name": "walker",
          "views": { "metresPerDot": 0.01, "groundRow": 200 },
          "colours": { "skin": "#E8C09A", "cloth": "#5A78B8" },
          "paint": { "sheet": 512, "shade": { "wide": ["#806050", 1] } },
          "rig": {
            "hips": { "from": [0, 0, 100], "to": [0, 0, 80] },
            "chest": { "from": [0, 0, 80], "to": [0, 0, 60], "parent": "hips" },
            "head": { "from": [0, 0, 50], "to": [0, 0, 20], "parent": "chest" },
            "upper.L": { "from": [26, 0, 66], "to": [30, 0, 92], "parent": "chest" },
            "lower.L": { "from": [30, 0, 92], "to": [32, 0, 120], "parent": "upper.L" },
            "thigh.L": { "from": [8, 0, 104], "to": [8, 0, 150], "parent": "hips" },
            "shin.L": { "from": [8, 0, 150], "to": [8, 2, 190], "parent": "thigh.L" },
            "foot.L": { "from": [8, 2, 190], "to": [8, -10, 196], "parent": "shin.L" }
          },
          "walk": { "step": 0.5 },
          "parts": [
            { "name": "body", "shape": "loft", "colour": "cloth", "steps": 12,
              "rows": { "20": [-8, 8, -8, 8], "60": [-16, 16, -10, 10], "106": [-15, 15, -10, 10] },
              "paint": [{ "kind": "ramp", "colour": "#203060", "rows": { "80": 0, "100": 1 } },
                        { "kind": "spot", "colour": "#E08070", "at": [0, -9, 40], "size": [5, 6, 5] }],
              "bones": ["hips", { "to": "chest" }, { "to": "head" }] },
            { "name": "arm.L", "shape": "tube", "colour": "skin", "columns": 10, "steps": 16,
              "path": [[26, 0, 64, 4], [30, 0, 92, 4], [32, 0, 122, 3]], "bones": ["upper.L", { "to": "lower.L" }],
              "paint": [{ "kind": "strands", "dark": "#A08060", "count": 4 }], "modifiers": [{ "kind": "mirror" }] },
            { "name": "leg.L", "shape": "tube", "colour": "skin", "columns": 12, "steps": 24,
              "path": [[8, 0, 102, 5], [8, 0, 150, 5], [8, 2, 194, 4]],
              "bones": ["hips", { "to": "thigh.L" }, { "to": "shin.L" }, { "to": "foot.L" }],
              "paint": [{ "kind": "table", "colours": { "0.8": [null], "0.81": ["#F0F0F0"] } }],
              "modifiers": [{ "kind": "mirror" }] }
          ]
        }
        """;

    // Hair on a round hull; what stands for KEYS says how it goes round the head.
    private const string Hair = """
        {
          "dlender": 1, "name": "hair",
          "views": { "metresPerDot": 0.01, "groundRow": 200 },
          "parts": [
            { "name": "hull", "shape": "loft", "guide": true, "round": 2,
              "rows": { "20": [-3, 3, -3, 3], "26": [-14, 14, -14, 14], "40": [-22, 22, -22, 22], "100": [-28, 28, -28, 28] } },
            { "name": "hair", "shape": "hair", "over": "hull", "parting": [0, 0], "crown": 36, "locks": 12, "hem": 90, KEYS }
          ]
        }
        """;

    // A cloth as wide as the front picture of Views, and a ball that is a melt.
    private const string Lined = """
        {
          "dlender": 1, "name": "lined",
          "views": { "metresPerDot": 0.01, "groundRow": 180, "front": { "picture": "front.png", "centre": 100 } },
          "paint": { "sheet": 512 },
          "parts": [
            { "name": "cloth", "shape": "loft", "colour": "#FFFFFF", "steps": 12,
              "rows": { "10": [-40, 40, -20, 20], "120": [-40, 40, -20, 20] },
              "paint": [{ "kind": "creases", "colour": "#802000", "size": 12, "rows": { "100": 1, "110": 0 } },
                        { "kind": "strands", "dark": "#2060A0", "count": 12, "rows": { "20": 0, "30": 1, "50": 0 }, "ragged": 0.6 },
                        { "kind": "line", "colour": "#108030", "view": "front", "points": [[-20, 90, 2], [0, 94, 4], [20, 90, 0]] }] },
            { "name": "ball", "shape": "melt", "size": 2, "triangles": 400, "pieces": [
                { "shape": "tube", "path": [[0, 0, 135, 12], [0, 0, 165, 12]] } ],
              "paint": [{ "kind": "line", "colour": "#C01070", "width": 4, "points": [[-8, -20, 150], [8, -20, 150]] }] }
          ]
        }
        """;

    // A box of 80 by 170 dots, 40 deep: its outline fills columns 60 to 140 of the front picture, 80 to 120 of the left.
    private const string Views = """
        { "metresPerDot": 0.01, "groundRow": 180,
          "front": { "picture": "front.png", "centre": 100 }, "left": { "picture": "left.png", "centre": 100 } }
        """;

    internal static void Register(List<Check> checks)
    {
        checks.Add(new("Models/Building", "FigureBuilder makes closed parts from a parts file, the same bytes twice", Build));
        checks.Add(new("Models/Building", "Hair sweeps round the head and ends as a closed fringe, the same bytes twice", Sweep));
        checks.Add(new("Models/Building", "RoundLog keeps a round and reads it back", Rounds));
        checks.Add(new("Models/Painting", "FigurePainter paints a figure on one sheet, the same bytes twice", Paint));
        checks.Add(new("Models/Painting", "A torn band, a thin line and the folds of a picture lie where a figure says", Line));
        checks.Add(new("Models/Rigging", "A figure gets its bones and walks, and its walk is checked and drawn", Walk));
        checks.Add(new("Models/Comparing", "A box is measured, compared with and drawn beside its pictures", Compare));
        checks.Add(new("Models/Comparing", "A pin through a sheet is told with both parts and its place", Specks));
    }

    private static void Build(CheckContext context)
    {
        FigureFile file = ReadFigure(Figure);
        BuiltFigure figure = FigureBuilder.Build(file);
        string names = string.Join(' ', figure.Parts.Select(part => part.Name));
        context.Require(names == "body hand.L hand.R strap skirt", $"the parts are {names}");
        int bad = MeshFaults.Find(figure.Model).BadEdges;
        context.Require(bad == 0, $"{bad} bad edges");
        context.Require(
            Glb(figure.Model).AsSpan().SequenceEqual(Glb(FigureBuilder.Build(ReadFigure(Figure)).Model)),
            "two builds differ"
        );

        string wrong = "";
        try
        {
            ReadFigure(Figure.Replace("\"steps\": 10", "\"stebs\": 10", StringComparison.Ordinal));
        }
        catch (MalformedFileException error)
        {
            wrong = error.Message;
        }

        context.Require(wrong.Contains("steps", StringComparison.Ordinal), $"a misspelt key says '{wrong}'");
    }

    private static void Sweep(CheckContext context)
    {
        const string Alike = "\"uneven\": 0, \"tips\": 0, \"tuck\": 0";
        double[] straight = Angles(Build(Alike));
        double[] swept = Angles(Build(Alike + ", \"flow\": 40"));
        context.Require(straight.Length == swept.Length, $"{straight.Length} places became {swept.Length}");
        double farthest = straight.Zip(swept, (from, to) => (to - from + 540) % 360 - 180).Max();
        context.Require(Math.Abs(farthest - 40) < 0.01, $"a flow of 40 degrees goes {farthest} round the head");

        const string Fringe = "\"arc\": [-75, 70], \"bulge\": 2, \"tips\": 6, \"tuck\": 1";
        double[] fringe = Angles(Build(Fringe));
        context.Require(
            fringe.Min() > -75.01 && fringe.Max() < 70.01,
            $"hair from -75 to 70 degrees goes from {fringe.Min()} to {fringe.Max()}"
        );
        const string Leaning = Fringe + ", \"flow\": { \"0\": 18, \"70\": 10, \"300\": -6 }, \"lean\": { \"0\": 1, \"300\": -1 }";
        context.Require(Glb(Build(Leaning)).AsSpan().SequenceEqual(Glb(Build(Leaning))), "two builds differ");

        Model Build(string keys)
        {
            Model model = FigureBuilder.Build(ReadFigure(Hair.Replace("KEYS", keys, StringComparison.Ordinal))).Model;
            int bad = MeshFaults.Find(model).BadEdges;
            context.Require(bad == 0, $"{bad} bad edges with {keys}");
            return model;
        }

        // How far round the head, from the front to the own left, every place below the crown lies.
        static double[] Angles(Model model) =>
            [
                .. model
                    .Meshes[0]
                    .Primitives[0]
                    .Positions.ToArray()
                    .Where(place => place.Y < 1.6f)
                    .Select(place => Math.Atan2(place.X, place.Z) * 180 / Math.PI),
            ];
    }

    private static void Rounds(CheckContext context)
    {
        string folder = context.CreateTempDirectory();
        var round = new Round
        {
            Mean = 91.5,
            Views = new Dictionary<string, double> { ["front"] = 91.5 },
            Gates = new Dictionary<string, FigureGate> { ["outlineMean"] = FigureGate.MoreThan(95, 91.5) },
            ViewsHash = "a",
        };
        RoundLog.Read(folder).Add(round, "{}"u8);
        RoundLog log = RoundLog.Read(folder);
        context.Require(log.Rounds.Count == 1, $"{log.Rounds.Count} rounds were read back");
        Round back = log.Rounds[0];
        context.Require(
            back is { Number: 1, Mean: 91.5, Missed: ["outlineMean"], ViewsHash: "a" }
                && back.Views["front"] == 91.5
                && back.Gates["outlineMean"].Over == 95,
            $"the round read back is {back}"
        );
        string verdict = log.Add(round with { Mean = 95.5 }, "{}"u8).Verdict;
        context.Require(verdict.StartsWith("better than round 1", StringComparison.Ordinal), $"the verdict is '{verdict}'");
    }

    private static void Paint(CheckContext context)
    {
        FigureFile file = ReadFigure(Walker);
        BuiltFigure figure = FigurePainter.Paint(file, FigureBuilder.Build(file));
        PaintedSheet sheet = figure.Sheet!;
        context.Require(
            sheet is { Size: 512, Pieces: > 4, Used: > 0.2, CopiedShare: > 0.01 and < 0.2, CreasedShare: 0 },
            $"the sheet is {sheet}"
        );

        using IByteSource source = ByteSource.FromMemory(figure.Model.Images[0].Data);
        using PixelBuffer colours = CodecRegistry
            .CreateDefault()
            .DecodeToBuffer(source, 0, DecodeLimits.Default, PixelFormat.Rgb8);
        context.Require(IsThere(colours, 0xF0, 0xF0, 0xF0), "the white of the table is not on the sheet");
        context.Require(IsThere(colours, 0x20, 0x30, 0x60), "the dark end of the ramp is not on the sheet");
        context.Require(
            Glb(figure.Model).AsSpan().SequenceEqual(Glb(FigurePainter.Paint(file, FigureBuilder.Build(file)).Model)),
            "two paintings differ"
        );
    }

    private static void Line(CheckContext context)
    {
        BuiltFigure torn = Paint(Lined, 60);
        PaintedSheet sheet = torn.Sheet!;
        context.Require(sheet.CopiedShare == 0, $"typed lines count as copied: {sheet.CopiedShare}");
        context.Require(sheet.CreasedShare > 0, "the fold of the picture is not on the cloth");
        BuiltFigure even = Paint(Lined.Replace("\"ragged\": 0.6", "\"ragged\": 0", StringComparison.Ordinal), 60);
        context.Require(
            !torn.Model.Images[0].Data.Span.SequenceEqual(even.Model.Images[0].Data.Span),
            "a torn band is painted as an even one"
        );
        double below = Paint(Lined, 112).Sheet!.CreasedShare;
        context.Require(below == 0, $"a fold below row 110 is on {below} of the cloth");

        BuiltFigure Paint(string figure, int foldRow)
        {
            FigureFile file = FigureFile.Read(
                Encoding.UTF8.GetBytes(figure),
                _ => ByteSource.FromMemory(Picture(60, 140, foldRow))
            );
            BuiltFigure painted = FigurePainter.Paint(file, FigureBuilder.Build(file));
            using IByteSource source = ByteSource.FromMemory(painted.Model.Images[0].Data);
            using PixelBuffer colours = CodecRegistry
                .CreateDefault()
                .DecodeToBuffer(source, 0, DecodeLimits.Default, PixelFormat.Rgb8);
            context.Require(IsThere(colours, 0x10, 0x80, 0x30), "the line seen from the front is not on the cloth");
            context.Require(IsThere(colours, 0xC0, 0x10, 0x70), "the line laid on the skin is not on the melt");
            return painted;
        }
    }

    private static void Walk(CheckContext context)
    {
        FigureFile file = ReadFigure(Walker);
        BuiltFigure figure = WalkClip.Make(file, FigureRig.Bind(file, FigureBuilder.Build(file)));
        using IByteSource glb = ByteSource.FromMemory(Glb(figure.Model));
        Model model = new GltfReader().Read(glb, ModelReadOptions.Default);
        context.Require(figure.Bones.Count == 13, $"the figure has {figure.Bones.Count} bones");
        context.Require(
            model is { Skins: [{ Joints.Count: 13 }], Animations: [{ Name: "walk" }] },
            $"the GLB has {model.Skins.Count} skins and {model.Animations.Count} clips"
        );

        MotionFaults faults = MotionFaults.Find(model, model.Animations[0], file.MetresPerDot);
        context.Require(faults.TornEdges == 0, $"{faults.TornEdges} edges tear");
        context.Require(faults.LongestStretch > 1.01, "nothing moves");
        context.Require(faults.GroundGap < 0.002, $"the lowest point leaves the ground by {faults.GroundGap} m");
        using PixelBuffer moments = MotionSheet.Draw(model, model.Animations[0], 64);
        context.Require(moments.Height >= 2 * 64, $"the moments are {moments.Width}x{moments.Height}");
    }

    private static bool IsThere(PixelBuffer picture, byte red, byte green, byte blue)
    {
        for (int y = 0; y < picture.Height; y++)
        {
            ReadOnlySpan<byte> row = picture.GetRow(0, y)[..(picture.Width * 3)];
            for (int at = 0; at < row.Length; at += 3)
                if (row[at] == red && row[at + 1] == green && row[at + 2] == blue)
                    return true;
        }

        return false;
    }

    private static void Compare(CheckContext context)
    {
        ReferenceSet references = ReferenceSet.Read(
            Encoding.UTF8.GetBytes(Views),
            name => ByteSource.FromMemory(name == "front.png" ? Picture(60, 140) : Picture(80, 120))
        );
        PictureMeasures measures = PictureMeasures.Of(references);
        context.Require(
            measures.Views[0] is { Width: 80, Height: 170 } && measures.Views[1].Width == 40,
            $"front {measures.Views[0].Width}x{measures.Views[0].Height}, left {measures.Views[1].Width} wide"
        );

        // The far-off viewer sees near edges a little larger, so the box ends a fifth of a dot inside its pictures.
        Model model = Box(new Vector3(0.398f, 0.002f, 0.198f), new Vector3(-0.398f, 1.698f, -0.198f));
        OutlineComparison outlines = OutlineComparison.Compare(model, references);
        context.Require(outlines.Mean == 100, $"the outlines agree to {outlines.Mean} %");
        MeshFaults faults = MeshFaults.Find(model);
        context.Require(faults.All.Count == 0, $"{faults.All.Count} faults in a closed box");
        using PixelBuffer sheet = ComparisonSheet.Draw(model, references, outlines, 64);
        context.Require(sheet.Height > 3 * 64, $"the sheet is {sheet.Width}x{sheet.Height}");

        Model wide = Box(new Vector3(0.458f, 0.002f, 0.198f), new Vector3(-0.398f, 1.698f, -0.198f));
        IReadOnlyList<OutlineFault> wrong = OutlineComparison.Compare(wide, references).Views[0].Faults;
        context.Require(
            wrong is [{ TooWide: true, Side: OutlineSide.OwnLeft, Dots: 6 }],
            $"6 dots too wide on its left are reported as [{string.Join("; ", wrong)}]"
        );
    }

    private static void Specks(CheckContext context)
    {
        // The pin goes through the sheet from behind and stands out by 2 dots; the button lies on the sheet.
        Model sheet = Box(new Vector3(-1, 0, 0.18f), new Vector3(1, 10, 0.2f));
        Model back = Box(new Vector3(-1, 0, -0.2f), new Vector3(1, 10, 0));
        Model pin = Box(new Vector3(0.28f, 6.98f, 0.05f), new Vector3(0.32f, 7.02f, 0.22f));
        Model button = Box(new Vector3(-0.32f, 6.98f, 0.2f), new Vector3(-0.28f, 7.02f, 0.22f));
        PartSpecks specks = PartSpecks.Find(Together(("sheet", sheet), ("back", back), ("pin", pin), ("button", button)));
        context.Require(
            specks.All is [{ Part: "pin", Around: "sheet" }, ..] && specks.All.All(speck => speck.Part == "pin"),
            $"the places are [{string.Join("; ", specks.All)}]"
        );
        float away = Vector3.Distance(specks.All[0].Place, new Vector3(0.3f, 7, 0.22f));
        context.Require(away < 0.04f, $"the pin is told {away} m from where it comes through");
    }

    private static Model Together(params (string Name, Model Model)[] parts) =>
        new()
        {
            Nodes = [.. parts.Select((part, i) => new ModelNode { Name = part.Name, Mesh = i })],
            SceneRoots = [.. Enumerable.Range(0, parts.Length)],
            Meshes = [.. parts.Select(part => part.Model.Meshes[0])],
        };

    private static FigureFile ReadFigure(string json) =>
        FigureFile.Read(Encoding.UTF8.GetBytes(json), name => throw new FileNotFoundException(name));

    private static byte[] Glb(Model model)
    {
        using var output = new MemoryStream();
        GlbWriter.Write(model, output);
        return output.ToArray();
    }

    /// <summary>
    /// A picture of 200 by 200 pixels, clear but for the columns given in rows 10 to 180, which are white, with a grey fold
    /// of 6 rows from <paramref name="foldRow"/> on.
    /// </summary>
    private static byte[] Picture(int from, int to, int foldRow = 200)
    {
        using PixelBuffer picture = PixelBuffer.Allocate(200, 200, PixelFormat.Rgba8);
        for (int y = 0; y < picture.Height; y++)
        {
            Span<byte> row = picture.GetRow(0, y);
            row.Clear();
            if (y is < 10 or >= 180)
                continue;
            for (int x = from; x < to; x++)
                (row[x * 4], row[(x * 4) + 1], row[(x * 4) + 2], row[(x * 4) + 3]) =
                    y >= foldRow && y < foldRow + 6
                        ? ((byte)150, (byte)150, (byte)150, (byte)255)
                        : ((byte)255, (byte)255, (byte)255, (byte)255);
        }

        using var output = new MemoryStream();
        CodecRegistry.CreateDefault().Encode("png", [new EncodeFrame(picture)], output, new EncoderOptions());
        return output.ToArray();
    }

    /// <summary>A closed box between two opposite corners, wound outwards.</summary>
    private static Model Box(Vector3 a, Vector3 b)
    {
        (Vector3 low, Vector3 high) = (Vector3.Min(a, b), Vector3.Max(a, b));
        var positions = new Vector3[8];
        for (int i = 0; i < 8; i++)
            positions[i] = new((i & 1) == 0 ? low.X : high.X, (i & 2) == 0 ? low.Y : high.Y, (i & 4) == 0 ? low.Z : high.Z);
        uint[] indices =
        [
            .. (uint[])[0, 2, 3, 0, 3, 1, 4, 5, 7, 4, 7, 6],
            .. (uint[])[0, 1, 5, 0, 5, 4, 2, 6, 7, 2, 7, 3],
            .. (uint[])[0, 4, 6, 0, 6, 2, 1, 3, 7, 1, 7, 5],
        ];
        return new Model
        {
            Nodes = [new ModelNode { Name = "box", Mesh = 0 }],
            SceneRoots = [0],
            Meshes = [new ModelMesh { Primitives = [new MeshPrimitive { Positions = positions, Indices = indices }] }],
        };
    }
}
