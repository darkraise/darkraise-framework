using System.Globalization;
using System.Numerics;
using System.Text;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Building;
using Darkraise.Models.Gltf;

namespace Darkraise.Tests.Models.Building;

/// <summary>Reads and builds parts files a test writes; a dot is a hundredth of a metre and the ground lies at row 200.</summary>
internal static class Figures
{
    public const string Views = """ "views": { "metresPerDot": 0.01, "groundRow": 200 } """;

    public static string File(params ReadOnlySpan<string> parts) =>
        $$"""{ "dlender": 1, {{Views}}, "parts": [ {{string.Join(", ", parts)}} ] }""";

    public static FigureFile Read(string json, BuildLimits? limits = null, Func<string, IByteSource>? open = null) =>
        FigureFile.Read(Encoding.UTF8.GetBytes(json), open ?? (path => throw new FileNotFoundException(path)), limits);

    public static BuiltFigure Build(params ReadOnlySpan<string> parts) => FigureBuilder.Build(Read(File(parts)));

    public static MeshPrimitive Mesh(this BuiltFigure figure, string part)
    {
        BuiltPart built = Assert.Single(figure.Parts, p => p.Name == part);
        return Assert.Single(figure.Model.Meshes[figure.Model.Nodes[built.Node].Mesh!.Value].Primitives);
    }

    /// <summary>A part's points as they are typed: x, y and row in dots.</summary>
    public static Vector3[] Dots(this BuiltFigure figure, string part) =>
        [.. figure.Mesh(part).Positions.ToArray().Select(p => new Vector3(p.X * 100, -p.Z * 100, 200 - (p.Y * 100)))];

    /// <summary>The volume the triangles enclose, in cubic dots; below 0 when they are wound inwards.</summary>
    public static double Volume(this MeshPrimitive mesh)
    {
        Vector3[] positions = mesh.Positions.ToArray();
        uint[] indices = mesh.Indices.ToArray();
        double volume = 0;
        for (int t = 0; t < indices.Length; t += 3)
        {
            (Vector3 a, Vector3 b, Vector3 c) = (positions[indices[t]], positions[indices[t + 1]], positions[indices[t + 2]]);
            volume += Vector3.Dot(a, Vector3.Cross(b, c)) / 6.0;
        }

        return volume * 1e6;
    }

    public static byte[] Glb(this BuiltFigure figure)
    {
        using var output = new MemoryStream();
        GlbWriter.Write(figure.Model, output);
        return output.ToArray();
    }

    public static string Text(double value) => value.ToString(CultureInfo.InvariantCulture);

    public static double Number(string text) => double.Parse(text, CultureInfo.InvariantCulture);
}
