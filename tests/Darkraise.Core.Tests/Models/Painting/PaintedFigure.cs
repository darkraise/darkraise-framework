using System.Numerics;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Building;
using Darkraise.Models.Editing;
using Darkraise.Models.Painting;
using Darkraise.Tests.Models.Building;

namespace Darkraise.Tests.Models.Painting;

/// <summary>A figure built and painted out of parts a test writes, and the colours it has.</summary>
internal sealed class PaintedFigure
{
    private readonly byte[] _sheet;
    private readonly int _size;

    private PaintedFigure(FigureFile file)
    {
        File = file;
        Figure = FigurePainter.Paint(file, FigureBuilder.Build(file));
        using IByteSource source = ByteSource.FromMemory(Figure.Model.Images[0].Data);
        using PixelBuffer sheet = CodecRegistry.CreateDefault().DecodeToBuffer(source, 0, DecodeLimits.Default, PixelFormat.Rgb8);
        _size = sheet.Width;
        _sheet = new byte[_size * _size * 3];
        for (int row = 0; row < _size; row++)
            sheet.GetRow(0, row)[..(_size * 3)].CopyTo(_sheet.AsSpan(row * _size * 3));
    }

    public FigureFile File { get; }

    public BuiltFigure Figure { get; }

    /// <summary>A file whose parts are painted on a small sheet.</summary>
    public static string Text(params ReadOnlySpan<string> parts) => TextWith("", parts);

    /// <summary>The same with more keys in the file's own paint.</summary>
    public static string TextWith(string paint, params ReadOnlySpan<string> parts) =>
        $$"""
            { "dlender": 1, {{Figures.Views}}, "paint": { "sheet": 512 {{(
                paint.Length > 0 ? ", " + paint : ""
            )}} }, "colours": { "red": "#FF0000" },
              "parts": [ {{string.Join(", ", parts)}} ] }
            """;

    public static PaintedFigure Of(params ReadOnlySpan<string> parts) => With("", parts);

    public static PaintedFigure With(string paint, params ReadOnlySpan<string> parts) =>
        new(Figures.Read(TextWith(paint, parts)));

    /// <summary>A whole file, whose pictures come from <paramref name="open"/>.</summary>
    public static PaintedFigure Read(string text, Func<string, IByteSource> open) => new(Figures.Read(text, null, open));

    public ModelMaterial MaterialOf(string part) => Figure.Model.Materials[Figure.Mesh(part).Material!.Value];

    /// <summary>The colour of the place of a part's skin that lies nearest to a point, typed in dots.</summary>
    public (int R, int G, int B) At(string part, double x, double y, double row)
    {
        MeshPrimitive mesh = Figure.Mesh(part);
        uint[] corners = mesh.Indices.ToArray();
        var point = new Vector3((float)(x * 0.01), (float)((200 - row) * 0.01), (float)(-y * 0.01));
        SurfaceHit hit = MeshSurfaceIndex.Build([new SurfaceGeometry(mesh.Positions.ToArray(), corners)]).Closest(point)!.Value;
        ReadOnlySpan<Vector2> places = mesh.TexCoords[0].Span;
        Vector2 place =
            (places[(int)corners[3 * hit.Triangle]] * hit.Barycentric.X)
            + (places[(int)corners[(3 * hit.Triangle) + 1]] * hit.Barycentric.Y)
            + (places[(int)corners[(3 * hit.Triangle) + 2]] * hit.Barycentric.Z);
        int at = (((int)(place.Y * _size) * _size) + (int)(place.X * _size)) * 3;
        return (_sheet[at], _sheet[at + 1], _sheet[at + 2]);
    }
}
