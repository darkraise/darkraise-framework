// Origin: https://pdfium.googlesource.com/pdfium/ (core/fpdfapi/page/cpdf_shadingpattern.cpp, cpdf_meshstream.cpp, core/fpdfapi/render/cpdf_rendershading.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using Darkraise.Graphics;
using Darkraise.Imaging.Primitives;
using Darkraise.Pdf.Color;
using Darkraise.Pdf.Content;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Rendering;

/// <summary>A gradient or a mesh of colours.</summary>
/// <param name="Paint">Its colours by the page's pixels; null when it paints nothing but the background.</param>
/// <param name="Cost">About how many steps a pixel takes.</param>
/// <param name="Background">What lies under it where it is a pattern, or null.</param>
/// <param name="Box">Where it can be seen, in its own space; null for everywhere.</param>
internal sealed record PdfShading(Paint? Paint, long Cost, Vector4? Background, ContentBox? Box)
{
    private const int FewestSteps = 256;
    private const int MostSteps = 4096;
    private const int MaxFunctions = 4;

    /// <summary>Reads a shading; null when it is damaged.</summary>
    /// <param name="source">A dictionary or a stream.</param>
    /// <param name="matrix">From its space to the page's pixels.</param>
    /// <param name="file">The shading's file.</param>
    /// <param name="work">What reading it counts for.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    internal static PdfShading? Read(
        PdfObject source,
        in Matrix3x2 matrix,
        PdfFile file,
        PdfWork work,
        CancellationToken cancellationToken
    )
    {
        PdfDictionary? dictionary = source as PdfDictionary ?? (source as PdfStream)?.Dictionary;
        if (
            dictionary is null
            || file.Colors.Find(dictionary["ColorSpace"], null, work, cancellationToken) is not { } space
            || space.Family == PdfColorFamily.Pattern
            || !Matrix3x2.Invert(matrix, out Matrix3x2 fromPage)
        )
        {
            return null;
        }

        int type = dictionary.GetInt32("ShadingType");
        PdfObject written = dictionary["Function"];
        PdfFunction[] functions = [];
        if (written is not PdfNull)
        {
            PdfObject[] sources = written is PdfArray several
                ? [.. several.Items.Take(MaxFunctions).Select(item => item.Resolved)]
                : [written];
            functions = [.. sources.Select(one => PdfFunction.Read(one, work, file.Limits.MaxStreamBytes, cancellationToken)!)];
        }

        if ((space.Family == PdfColorFamily.Indexed && (type < 4 || functions.Length > 0)) || type is < 1 or > 7)
            return null;
        int inputs = type == 1 ? 2 : 1;
        bool hasNone = functions.Length == 0 && type >= 4,
            hasOne = functions is [{ } single] && single.Inputs == inputs && single.Outputs == space.Components,
            hasEach =
                functions.Length == space.Components
                && Array.TrueForAll(functions, one => one is not null && one.Inputs == inputs && one.Outputs == 1);
        if (!hasNone && !hasOne && !hasEach)
            return null;

        var colors = new FunctionColors(functions, space);
        Vector4? background = null;
        if (dictionary.GetArray("Background") is { } under && under.Count >= space.Components)
        {
            float[] values = DrawingState.GetNumbers(under);
            background = new Vector4(PdfImage.Round(space.GetRgb(values.AsSpan(0, space.Components))) / 255, 1);
        }

        ContentBox? box = dictionary.GetArray("BBox") is { } around ? ContentReader.ReadBox(around) : null;
        long cost = 1;
        Paint? paint;
        switch (type)
        {
            case 1:
                paint = PlanePaint.Read(dictionary, colors, fromPage);
                cost = colors.Cost;
                break;
            case 2:
                paint = AxialPaint.Read(dictionary, colors, fromPage, work);
                break;
            case 3:
                paint = RadialPaint.Read(dictionary, colors, fromPage, work);
                break;
            default:
                paint = source is PdfStream stream
                    ? MeshReader.Read(stream, type, colors, matrix, file, work, cancellationToken)
                    : null;
                break;
        }

        return new PdfShading(paint, cost, background, box);
    }

    private static float Get(PdfArray? array, int index, float otherwise) =>
        array is null ? otherwise : (float)((array[index] as PdfNumber)?.Value ?? 0);

    private static bool Extends(PdfDictionary dictionary, int index) =>
        dictionary.GetArray("Extend")?[index] is PdfBoolean { Value: true };

    // The step of a place from 0 to 1, or -1 for none.
    private static int GetStep(float place, int count, bool extendsStart, bool extendsEnd)
    {
        if (place < 0)
            return extendsStart ? 0 : -1;
        if (place > 1)
            return extendsEnd ? count - 1 : -1;
        return float.IsNaN(place) ? -1 : (int)MathF.Round(place * (count - 1));
    }

    /// <summary>The colours a shading's functions give, or its colour space alone.</summary>
    internal sealed class FunctionColors(PdfFunction[] functions, PdfColorSpace space)
    {
        private readonly float[] _values = new float[Math.Max(space.Components, functions.Sum(function => function.Outputs))];

        internal bool HasFunctions => functions.Length > 0;

        internal int Components => space.Components;

        internal long Cost => space.Cost + functions.Sum(function => function.Cost);

        internal Vector4 Get(ReadOnlySpan<float> inputs)
        {
            int at = 0;
            foreach (PdfFunction function in functions)
            {
                if (function.Call(inputs, _values.AsSpan(at, function.Outputs)))
                    at += function.Outputs;
            }

            return GetColor(_values.AsSpan(0, space.Components));
        }

        internal Vector4 GetColor(ReadOnlySpan<float> values) => new(PdfImage.Round(space.GetRgb(values)) / 255, 1);

        /// <summary>The colours from one input to another that lies some pixels further, at least one a pixel.</summary>
        internal Vector4[] GetSteps(float from, float to, float pixels, PdfWork work)
        {
            int count = pixels > FewestSteps ? (int)Math.Min(pixels, MostSteps) : FewestSteps;
            work.Charge(count * Cost);
            var steps = new Vector4[count];
            for (int i = 0; i < count; i++)
                steps[i] = Get([((to - from) * i / (count - 1)) + from]);
            return steps;
        }
    }

    private sealed class PlanePaint(FunctionColors colors, Matrix3x2 fromPage, ContentBox domain) : Paint
    {
        internal static PlanePaint? Read(PdfDictionary dictionary, FunctionColors colors, in Matrix3x2 fromPage)
        {
            Matrix3x2 matrix = PdfMatrix.Read(dictionary.GetArray("Matrix")) ?? Matrix3x2.Identity;
            if (!Matrix3x2.Invert(matrix, out Matrix3x2 toDomain))
                return null;
            PdfArray? domain = dictionary.GetArray("Domain");
            return new PlanePaint(
                colors,
                fromPage * toDomain,
                new ContentBox(Get(domain, 0, 0), Get(domain, 2, 0), Get(domain, 1, 1), Get(domain, 3, 1))
            );
        }

        public override void Fill(in Matrix3x2D toPaint, int x, int y, Span<Vector4> pixels)
        {
            for (int i = 0; i < pixels.Length; i++)
            {
                Vector2 at = Vector2.Transform(new Vector2(x + i + 0.5f, y + 0.5f), fromPage);
                pixels[i] = domain.Contains(at) ? colors.Get([at.X, at.Y]) : Vector4.Zero;
            }
        }
    }

    private sealed class AxialPaint(Vector4[] steps, Matrix3x2 fromPage, Vector2 start, Vector2 along, bool before, bool after)
        : Paint
    {
        internal static AxialPaint? Read(PdfDictionary dictionary, FunctionColors colors, in Matrix3x2 fromPage, PdfWork work)
        {
            if (dictionary.GetArray("Coords") is not { } points)
                return null;
            var start = new Vector2(Get(points, 0, 0), Get(points, 1, 0));
            Vector2 span = new Vector2(Get(points, 2, 0), Get(points, 3, 0)) - start;
            float length = span.LengthSquared();
            if (!(length > 0))
                return null;
            PdfArray? domain = dictionary.GetArray("Domain");
            Vector2 along = span / length;
            float pixels =
                1
                / new Vector2(
                    Vector2.Dot(new Vector2(fromPage.M11, fromPage.M12), along),
                    Vector2.Dot(new Vector2(fromPage.M21, fromPage.M22), along)
                ).Length();
            Vector4[] steps = colors.GetSteps(Get(domain, 0, 0), Get(domain, 1, 1), pixels, work);
            return new AxialPaint(steps, fromPage, start, along, Extends(dictionary, 0), Extends(dictionary, 1));
        }

        public override void Fill(in Matrix3x2D toPaint, int x, int y, Span<Vector4> pixels)
        {
            float place = Vector2.Dot(Vector2.Transform(new Vector2(x + 0.5f, y + 0.5f), fromPage) - start, along),
                step = Vector2.Dot(new Vector2(fromPage.M11, fromPage.M12), along);
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] = GetStep(place + (i * step), steps.Length, before, after) is var at and >= 0
                    ? steps[at]
                    : Vector4.Zero;
        }
    }

    private sealed class RadialPaint(
        Vector4[] steps,
        Matrix3x2 fromPage,
        Vector2 start,
        float startRadius,
        Vector2 along,
        float growth,
        bool before,
        bool after
    ) : Paint
    {
        private const float Tiny = 0.0001f;

        internal static RadialPaint? Read(PdfDictionary dictionary, FunctionColors colors, in Matrix3x2 fromPage, PdfWork work)
        {
            if (dictionary.GetArray("Coords") is not { } points)
                return null;
            var start = new Vector2(Get(points, 0, 0), Get(points, 1, 0));
            float radius = Get(points, 2, 0);
            Vector2 end = new(Get(points, 3, 0), Get(points, 4, 0));
            PdfArray? domain = dictionary.GetArray("Domain");
            float growth = Get(points, 5, 0) - radius,
                pixels = ((end - start).Length() + Math.Abs(growth)) / MathF.Sqrt(Math.Abs(fromPage.GetDeterminant()));
            Vector4[] steps = colors.GetSteps(Get(domain, 0, 0), Get(domain, 1, 1), pixels, work);
            return new RadialPaint(
                steps,
                fromPage,
                start,
                radius,
                end - start,
                growth,
                Extends(dictionary, 0),
                Extends(dictionary, 1)
            );
        }

        public override void Fill(in Matrix3x2D toPaint, int x, int y, Span<Vector4> pixels)
        {
            float a = along.LengthSquared() - (growth * growth);
            bool isShrinking = growth < 0 && (int)along.Length() < -growth;
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = Vector4.Zero;
                Vector2 at = Vector2.Transform(new Vector2(x + i + 0.5f, y + 0.5f), fromPage) - start;
                float b = -2 * (Vector2.Dot(at, along) + (startRadius * growth)),
                    c = at.LengthSquared() - (startRadius * startRadius),
                    place;
                if (Math.Abs(b) < Tiny)
                {
                    place = MathF.Sqrt(-c / a);
                }
                else if (Math.Abs(a) < Tiny)
                {
                    place = -c / b;
                }
                else
                {
                    float under = (b * b) - (4 * a * c);
                    if (under < 0)
                        continue;
                    float root = MathF.Sqrt(under),
                        first = (-b - root) / (2 * a),
                        second = (-b + root) / (2 * a);
                    if (a <= 0)
                        (first, second) = (second, first);
                    place = isShrinking ? (first >= 0 || before ? first : second) : (second <= 1 || after ? second : first);
                    if (startRadius + (place * growth) < 0)
                        continue;
                }

                if (GetStep(place, steps.Length, before, after) is var step and >= 0)
                    pixels[i] = steps[step];
            }
        }
    }

    /// <summary>A mesh whose red is a place in a table of colours.</summary>
    internal sealed class StepsPaint(Paint mesh, Vector4[] steps) : Paint
    {
        internal override long CountWork(in Matrix3x2D toPaint, RectI area) => mesh.CountWork(toPaint, area);

        public override void Fill(in Matrix3x2D toPaint, int x, int y, Span<Vector4> pixels) =>
            Fill(toPaint, x, y, pixels, CancellationToken.None);

        internal override void Fill(
            in Matrix3x2D toPaint,
            int x,
            int y,
            Span<Vector4> pixels,
            CancellationToken cancellationToken
        )
        {
            mesh.Fill(toPaint, x, y, pixels, cancellationToken);
            foreach (ref Vector4 pixel in pixels)
            {
                if (pixel.W > 0)
                    pixel =
                        steps[Math.Clamp((int)MathF.Round(pixel.X / pixel.W * (steps.Length - 1)), 0, steps.Length - 1)]
                        * pixel.W;
            }
        }
    }
}
