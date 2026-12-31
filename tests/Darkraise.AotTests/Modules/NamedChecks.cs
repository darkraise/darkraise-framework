using System.Globalization;
using System.Text;
using Darkraise.Imaging;
using Darkraise.Models.Building;
using Darkraise.Models.Gltf;
using Darkraise.Models.Polygons;

namespace Darkraise.AotTests.Modules;

/// <summary>The values that a parts file and a mesh file name: sums of them, chance by a seed, and one set from outside.</summary>
internal static class NamedChecks
{
    // The first draw between 0 and 1 of the seed 1 for the name wide, as the core's tests have it.
    private const double Drawn = 0.733396576865781;

    private static readonly Dictionary<string, string> NothingSet = [];

    internal static void Register(List<Check> checks)
    {
        checks.Add(new("Models/Building", "A parts file with names, sums and a draw builds as the one typed out", BuildFigure));
        checks.Add(new("Models/Polygons", "A mesh file with names reads as the one typed out, a value set too", ReadMesh));
        checks.Add(new("Models/Building", "A name that is not there and a division by 0 are refused at their place", Refuse));
    }

    private static void BuildFigure(CheckContext context)
    {
        FigureFile named = Figure(
            """
            "named": { "top": 60, "wide": "=any(0, 1)", "half": "=(wide+19)/2", "cloth": "#5A78B8" },
            """,
            "\"=cloth\"",
            "\"=top+12\": [\"=-half\", \"=half\", -7, 7], \"200\": [-10, 10, \"=-14/2\", 7]"
        );
        string half = ((Drawn + 19) / 2).ToString("G15", CultureInfo.InvariantCulture);
        FigureFile typed = Figure("", "\"#5A78B8\"", $"\"72\": [-{half}, {half}, -7, 7], \"200\": [-10, 10, -7, 7]");
        context.Require(named.UsesSeed && !typed.UsesSeed, $"the seed is used: {named.UsesSeed} and {typed.UsesSeed}");
        BuiltFigure one = FigureBuilder.Build(named);
        BuiltFigure other = FigureBuilder.Build(typed);
        context.Require(one.Numbers == other.Numbers, $"{one.Numbers} numbers, typed out {other.Numbers}");
        context.Require(Glb(one).AsSpan().SequenceEqual(Glb(other)), "the two figures differ");

        static FigureFile Figure(string names, string colour, string rows) =>
            FigureFile.Read(
                Encoding.UTF8.GetBytes(
                    $$"""
                    { "dlender": 1, "name": "bag", "views": { "metresPerDot": 0.01, "groundRow": 200 }, {{names}}
                      "parts": [{ "name": "bag", "shape": "loft", "colour": {{colour}}, "steps": 6, "rows": { {{rows}} } }] }
                    """
                ),
                _ => throw new FileNotFoundException()
            );

        static byte[] Glb(BuiltFigure figure)
        {
            using var output = new MemoryStream();
            GlbWriter.Write(figure.Model, output);
            return output.ToArray();
        }
    }

    private static void ReadMesh(CheckContext context)
    {
        string folder = context.CreateTempDirectory();
        string named = Write(
            "named",
            "\"named\": { \"wide\": 0.2, \"high\": \"=wide*2\", \"what\": \"clay\" },",
            "\"=-wide/2\"",
            "\"=high\"",
            "\"=what\""
        );
        context.Require(Same(NothingSet, "-0.1", "0.4", "\"clay\""), "it is not the one typed out");
        var set = new Dictionary<string, string> { ["wide"] = "0.3", ["what"] = "tin" };
        context.Require(Same(set, "-0.15", "0.6", "\"tin\""), "with two values set it is not the one typed out");

        string Write(string name, string names, string left, string high, string what) =>
            context.WriteFile(
                folder,
                name + ".json",
                Encoding.UTF8.GetBytes(
                    $$"""
                    { "version": 1, "name": "leaf", {{names}} "points": [{{left}}, 0, 0, 0.1, 0, 0, 0, 0, {{high}}],
                      "sizes": [3], "corners": [0, 1, 2], "materials": [{ "name": {{what}} }] }
                    """
                )
            );

        bool Same(Dictionary<string, string> values, string left, string high, string what) =>
            Bytes(named, values).AsSpan().SequenceEqual(Bytes(Write("typed", "", left, high, what), NothingSet));

        static byte[] Bytes(string path, Dictionary<string, string> values)
        {
            using var output = new MemoryStream();
            PolygonMeshFile.Read(path, new Dictionary<string, AnimateStep>(), values).Write(output);
            return output.ToArray();
        }
    }

    private static void Refuse(CheckContext context)
    {
        Require("=wied*2", "'wide'");
        Require("=1/(wide-0.2)", "points[0]");

        void Require(string sum, string part)
        {
            string said = "";
            try
            {
                PolygonMeshFile.Read(
                    Encoding.UTF8.GetBytes(
                        $$"""{ "version": 1, "named": { "wide": 0.2 }, "points": ["{{sum}}", 0, 0], "sizes": [], "corners": [] }"""
                    )
                );
            }
            catch (MalformedFileException error)
            {
                said = error.Message;
            }

            context.Require(said.Contains(part, StringComparison.Ordinal), $"{sum} says '{said}'");
        }
    }
}
