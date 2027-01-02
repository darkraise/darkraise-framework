// Origin: https://github.com/linebender/resvg/blob/v0.45.1/crates/usvg/src/parser/filter.rs
// Version: usvg 0.45.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using Darkraise.Graphics.Svg.Document;
using Darkraise.Graphics.Svg.Syntax;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics.Svg.Scene;

internal sealed partial class SvgConverter
{
    // More octaves than these change no pixel.
    private const int MaxOctaves = 20;
    private const int MaxKernel = 1 << 16;

    private static readonly SvgFilterFlood Nothing = new(new ColorRgba(0, 0, 0, 0));

    private static ReadOnlySpan<float> AlphaRow => [0, 0, 0, 1, 0];

    /// <param name="holder">The element the steps lie in.</param>
    /// <param name="region">The filter's region.</param>
    /// <param name="box">The box that is the unit of the steps' numbers, if any.</param>
    /// <param name="state">Where the filter is used.</param>
    private List<SvgFilterStep> GetSteps(SvgNode holder, RectD region, RectD? box, State state)
    {
        _work.Charge(holder.Children.Count);
        var steps = new List<SvgFilterStep>();
        var names = new Dictionary<string, int>();
        foreach (SvgNode node in holder.Elements)
        {
            if (!node.Name.StartsWith("fe", StringComparison.Ordinal))
                continue;
            _work.AddElement();
            _work.Charge(node.Length + node.Children.Count);
            RectD area = GetStepRegion(node, region, box, state);
            if (!area.HasArea())
                break;
            if (GetStep(node, area, box, state, new Inputs(names, steps.Count)) is not { } step)
                continue;
            // An offset moves what the step before it made, and a tile of that is still as large as it was.
            bool isTilePassedOn = step is SvgFilterOffset { Input: >= 0 } && !HasRegion(node);
            steps.Add(
                step with
                {
                    Region = area,
                    Tile = isTilePassedOn ? steps[step.Inputs[0]].Tile : area,
                    IsLinear = node.FindValue("color-interpolation-filters") != "sRGB",
                }
            );
            if (node.Get("result") is { } name)
                names[name] = steps.Count - 1;
        }

        return steps;
    }

    private static bool HasRegion(SvgNode node) => node.Has("x") || node.Has("y") || node.Has("width") || node.Has("height");

    // What an attribute leaves open is the filter's region.
    private static RectD GetStepRegion(SvgNode node, RectD region, RectD? box, State state)
    {
        double x = Number("x", box?.X ?? 0, box?.Width ?? 1) ?? region.X,
            y = Number("y", box?.Y ?? 0, box?.Height ?? 1) ?? region.Y;
        return new RectD(
            x,
            y,
            Number("width", 0, box?.Width ?? 1) ?? region.Width,
            Number("height", 0, box?.Height ?? 1) ?? region.Height
        );

        double? Number(string attribute, double start, double unit) =>
            node.GetLength(attribute) is null ? null
            : box is null ? GetLength(node, attribute, state)
            : start + (GetLength(node, attribute, true, state, default) * unit);
    }

    private SvgFilterStep? GetStep(SvgNode node, RectD area, RectD? box, State state, Inputs inputs)
    {
        double unitX = box?.Width ?? 1,
            unitY = box?.Height ?? 1;
        int input = inputs.Get(node, "in");
        switch (node.Name)
        {
            case "feBlend":
                return new SvgFilterBlend(input, inputs.Get(node, "in2"), ParseBlend(node.Get("mode")));
            case "feColorMatrix":
                return new SvgFilterMatrix(input, GetMatrix(node));
            case "feComponentTransfer":
                return new SvgFilterTransfer(input, GetTables(node));
            case "feComposite":
                return GetComposite(node, input, inputs.Get(node, "in2"));
            case "feConvolveMatrix":
                return GetConvolution(node, input) ?? (SvgFilterStep)Nothing;
            case "feDisplacementMap":
                return new SvgFilterDisplacement(
                    input,
                    inputs.Get(node, "in2"),
                    (node.GetNumber("scale") ?? 0) * (unitX + unitY) / 2,
                    ParseChannel(node.Get("xChannelSelector")),
                    ParseChannel(node.Get("yChannelSelector"))
                );
            case "feDropShadow":
                (double shadowX, double shadowY) = GetDeviation(node, 2);
                return new SvgFilterShadow(
                    input,
                    (node.GetNumber("dx") ?? 2) * unitX,
                    (node.GetNumber("dy") ?? 2) * unitY,
                    shadowX * unitX,
                    shadowY * unitY,
                    GetFlood(node)
                );
            case "feFlood":
                return new SvgFilterFlood(GetFlood(node));
            case "feGaussianBlur":
                (double blurX, double blurY) = GetDeviation(node, 0);
                return new SvgFilterBlur(input, blurX * unitX, blurY * unitY);
            case "feImage":
                return GetFilterPicture(node, area, state) is { } root ? new SvgFilterPicture(root) : Nothing;
            case "feDiffuseLighting" or "feSpecularLighting":
                return GetLighting(node, input) ?? (SvgFilterStep)Nothing;
            case "feMerge":
                _work.AddNumbers(node.Children.Count);
                return new SvgFilterMerge([.. node.Elements.Select(GetLayer)]);
            case "feMorphology":
                return GetMorphology(node, input, unitX, unitY);
            case "feOffset":
                return new SvgFilterOffset(input, (node.GetNumber("dx") ?? 0) * unitX, (node.GetNumber("dy") ?? 0) * unitY);
            case "feTile":
                return new SvgFilterTile(input);
            case "feTurbulence":
                return GetNoise(node);
            default:
                return null;
        }

        int GetLayer(SvgNode layer)
        {
            _work.Charge(layer.Length);
            return inputs.Get(layer, "in");
        }
    }

    private List<double>? GetNumbers(SvgNode node, string attribute)
    {
        if (node.Get(attribute) is { } text)
            _work.ChargeReading(text);
        return node.GetNumbers(attribute);
    }

    private static ColorRgba GetFlood(SvgNode node)
    {
        ColorRgba color =
            (node.Get("flood-color") == "currentColor" ? node.Find("color")?.GetColor("color") : node.GetColor("flood-color"))
            ?? SvgColors.Black;
        return color with { A = (byte)((color.A * (node.GetOpacity("flood-opacity") ?? 1)) + 0.5) };
    }

    private (double X, double Y) GetDeviation(SvgNode node, double otherwise)
    {
        if (!node.Has("stdDeviation"))
            return (otherwise, otherwise);
        (double x, double y) = GetNumbers(node, "stdDeviation") switch
        {
            [double both] => (both, both),
            [double first, double second] => (first, second),
            _ => (0, 0),
        };
        return (Math.Max(x, 0), Math.Max(y, 0));
    }

    private static int ParseChannel(string? name) =>
        name switch
        {
            "R" => 0,
            "G" => 1,
            "B" => 2,
            _ => 3,
        };

    private float[] GetMatrix(SvgNode node)
    {
        List<double>? values = GetNumbers(node, "values");
        switch (node.Get("type"))
        {
            case "saturate" when values is not null:
                return Saturation((float)(values.Count > 0 ? Math.Max(values[0], 0) : 1));
            case "hueRotate" when values is not null:
                return HueRotation(values.Count > 0 ? values[0] : 0);
            case "luminanceToAlpha":
                return [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0.2125f, 0.7154f, 0.0721f, 0, 0];
            case not ("saturate" or "hueRotate") when values is { Count: 20 }:
                return [.. values.Select(value => (float)value)];
            default:
                return [1, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 1, 0, 0, .. AlphaRow];
        }
    }

    private static float[] Saturation(float s) =>
        [
            0.213f + (0.787f * s),
            0.715f - (0.715f * s),
            0.072f - (0.072f * s),
            0,
            0,
            0.213f - (0.213f * s),
            0.715f + (0.285f * s),
            0.072f - (0.072f * s),
            0,
            0,
            0.213f - (0.213f * s),
            0.715f - (0.715f * s),
            0.072f + (0.928f * s),
            0,
            0,
            .. AlphaRow,
        ];

    private static float[] HueRotation(double degrees)
    {
        (double sine, double cosine) = Math.SinCos(degrees * Math.PI / 180);
        float s = (float)sine,
            c = (float)cosine;
        return
        [
            0.213f + (0.787f * c) - (0.213f * s),
            0.715f - (0.715f * c) - (0.715f * s),
            0.072f - (0.072f * c) + (0.928f * s),
            0,
            0,
            0.213f - (0.213f * c) + (0.143f * s),
            0.715f + (0.285f * c) + (0.140f * s),
            0.072f - (0.072f * c) - (0.283f * s),
            0,
            0,
            0.213f - (0.213f * c) - (0.787f * s),
            0.715f - (0.715f * c) + (0.715f * s),
            0.072f + (0.928f * c) + (0.072f * s),
            0,
            0,
            .. AlphaRow,
        ];
    }

    private byte[]?[] GetTables(SvgNode node)
    {
        var tables = new byte[]?[4];
        foreach (SvgNode child in node.Elements)
        {
            int channel = child.Name switch
            {
                "feFuncR" => 0,
                "feFuncG" => 1,
                "feFuncB" => 2,
                "feFuncA" => 3,
                _ => -1,
            };
            if (channel < 0)
                continue;
            float[] values = [.. (GetNumbers(child, "tableValues") ?? []).Select(value => (float)value)];
            _work.Charge(256 + child.Length);
            Func<float, float>? function = child.Get("type") switch
            {
                "table" when values.Length > 0 => Table(values),
                "discrete" when values.Length > 0 => c => values[Math.Min((int)(c * values.Length), values.Length - 1)],
                "linear" => Linear(Number("slope", 1), Number("intercept", 0)),
                "gamma" => Gamma(Number("amplitude", 1), Number("exponent", 1), Number("offset", 0)),
                "identity" or "table" or "discrete" => c => c,
                _ => null,
            };
            if (function is not null)
            {
                _work.AddNumbers(256 / 8);
                tables[channel] = MakeTable(function);
            }

            float Number(string attribute, float otherwise) => (float)(child.GetNumber(attribute) ?? otherwise);
        }

        return tables;
    }

    private static Func<float, float> Table(float[] values) =>
        c =>
        {
            int last = values.Length - 1,
                at = Math.Min((int)(c * last), last);
            return at == last ? values[at] : values[at] + (((c * last) - at) * (values[at + 1] - values[at]));
        };

    private static Func<float, float> Linear(float slope, float intercept) => c => (slope * c) + intercept;

    private static Func<float, float> Gamma(float amplitude, float exponent, float offset) =>
        c => (amplitude * MathF.Pow(c, exponent)) + offset;

    private static byte[] MakeTable(Func<float, float> function)
    {
        var table = new byte[256];
        for (int i = 0; i < table.Length; i++)
            table[i] = (byte)((Math.Clamp(function(i / 255f), 0, 1) * 255) + 0.5f);
        return table;
    }

    private static SvgFilterStep GetComposite(SvgNode node, int upper, int lower)
    {
        if (node.Get("operator") is not ("in" or "out" or "atop" or "xor" or "arithmetic"))
            return new SvgFilterMerge(lower, upper);
        PorterDuff? operation = node.Get("operator") switch
        {
            "in" => PorterDuff.SourceIn,
            "out" => PorterDuff.SourceOut,
            "atop" => PorterDuff.SourceAtop,
            "xor" => PorterDuff.Xor,
            _ => null,
        };
        if (operation is { } known)
            return new SvgFilterComposite(upper, lower, known);
        return new SvgFilterArithmetic(upper, lower, new Vector4(Number("k1"), Number("k2"), Number("k3"), Number("k4")));

        float Number(string attribute) => (float)(node.GetNumber(attribute) ?? 0);
    }

    private SvgFilterConvolve? GetConvolution(SvgNode node, int input)
    {
        (double columns, double rows) = GetNumbers(node, "order") switch
        {
            [double both] => (both, both),
            [double first, double second, ..] => (first, second),
            _ => (3, 3),
        };
        (columns, rows) = (Math.Truncate(columns), Math.Truncate(rows));
        if (!(columns > 0 && rows > 0))
            (columns, rows) = (3, 3);
        List<double>? kernel = GetNumbers(node, "kernelMatrix");
        if (kernel is null || kernel.Count > MaxKernel || kernel.Count != columns * rows)
            return null;
        _work.AddNumbers(kernel.Count);
        double sum = Math.Round(kernel.Sum(), 6),
            divisor = node.GetNumber("divisor") ?? (sum == 0 ? 1 : sum),
            targetX = Math.Truncate(node.GetNumber("targetX") ?? Math.Floor(columns / 2)),
            targetY = Math.Truncate(node.GetNumber("targetY") ?? Math.Floor(rows / 2));
        if ((float)divisor == 0 || !(targetX >= 0 && targetX < columns && targetY >= 0 && targetY < rows))
            return null;
        return new SvgFilterConvolve(
            input,
            [.. kernel.Select(value => (float)value)],
            (int)columns,
            (int)rows,
            (int)targetX,
            (int)targetY,
            (float)divisor,
            (float)(node.GetNumber("bias") ?? 0),
            node.Get("edgeMode") switch
            {
                "none" => SvgFilterEdge.None,
                "wrap" => SvgFilterEdge.Wrap,
                _ => SvgFilterEdge.Duplicate,
            },
            node.Get("preserveAlpha") == "true"
        );
    }

    private SvgFilterMorphology GetMorphology(SvgNode node, int input, double unitX, double unitY)
    {
        (double x, double y) = GetNumbers(node, "radius") switch
        {
            [double both] => (both, both),
            [double first, double second] => (first, second),
            _ => (0, 0),
        };
        // A radius of zero counts as one, as browsers have it.
        x = x == 0 ? 1 : x;
        y = y == 0 ? 1 : y;
        if (x < 0 || y < 0)
            (x, y) = (1, 1);
        return new SvgFilterMorphology(input, node.Get("operator") == "dilate", x * unitX, y * unitY);
    }

    private SvgFilterNoise GetNoise(SvgNode node)
    {
        (double x, double y) = GetNumbers(node, "baseFrequency") switch
        {
            [double both] => (both, both),
            [double first, double second] => (first, second),
            _ => (0, 0),
        };
        if (x < 0 || y < 0)
            (x, y) = (0, 0);
        return new SvgFilterNoise(
            x,
            y,
            (int)Math.Clamp(Math.Round(node.GetNumber("numOctaves") ?? 1), 0, MaxOctaves),
            (int)Math.Clamp(Math.Truncate(node.GetNumber("seed") ?? 0), -int.MaxValue, int.MaxValue),
            node.Get("stitchTiles") == "stitch",
            node.Get("type") == "fractalNoise"
        );
    }

    private SvgFilterLighting? GetLighting(SvgNode node, int input)
    {
        SvgNode? source = node.Elements.FirstOrDefault(child =>
            child.Name is "feDistantLight" or "fePointLight" or "feSpotLight"
        );
        if (source is null)
            return null;
        _work.Charge(source.Length);
        double? exponent = null;
        if (node.Name == "feSpecularLighting")
        {
            exponent = node.GetNumber("specularExponent") ?? 1;
            if (exponent is not (>= 1 and <= 128))
                return null;
        }

        ColorRgba color = node.Get("lighting-color") switch
        {
            null => new ColorRgba(255, 255, 255, 255),
            "currentColor" => node.Find("color")?.GetColor("color") ?? SvgColors.Black,
            { } text => SvgColors.Parse(text) ?? new ColorRgba(255, 255, 255, 255),
        };
        return new SvgFilterLighting(
            input,
            GetLight(source),
            node.GetNumber("surfaceScale") ?? 1,
            node.GetNumber(exponent is null ? "diffuseConstant" : "specularConstant") ?? 1,
            exponent,
            color
        );
    }

    private static SvgLight GetLight(SvgNode node)
    {
        switch (node.Name)
        {
            case "feDistantLight":
                (double azimuthSine, double azimuthCosine) = Math.SinCos(Number("azimuth") * Math.PI / 180);
                (double heightSine, double heightCosine) = Math.SinCos(Number("elevation") * Math.PI / 180);
                return new SvgDistantLight(
                    new Vector3((float)(azimuthCosine * heightCosine), (float)(azimuthSine * heightCosine), (float)heightSine)
                );
            case "fePointLight":
                return new SvgPointLight(Number("x"), Number("y"), Number("z"));
            default:
                double exponent = node.GetNumber("specularExponent") ?? 1;
                return new SvgSpotLight(
                    Number("x"),
                    Number("y"),
                    Number("z"),
                    Number("pointsAtX"),
                    Number("pointsAtY"),
                    Number("pointsAtZ"),
                    exponent < 0 ? 1 : exponent,
                    node.GetNumber("limitingConeAngle")
                );
        }

        double Number(string attribute) => node.GetNumber(attribute) ?? 0;
    }

    // Another element of the document, whose origin is the corner of the step's region, or a picture inside the region.
    private SvgGroup? GetFilterPicture(SvgNode node, RectD area, State state)
    {
        var root = new SvgGroup();
        Matrix3x2D corner = Matrix3x2D.Translation(area.X, area.Y);
        if (_tree.Linked(node) is { } element)
        {
            Enter();
            var placed = new SvgGroup { Transform = corner, RootTransform = corner };
            AddElement(element, state, placed);
            placed.Measure();
            if (placed.Children.Count > 0)
                root.Children.Add(placed);
            _depth--;
        }
        else if (node.Get("href") is { } href && GetImage(href) is { } image)
        {
            root.Children.Add(CreatePicture(image, area, node.Aspect, GetSampling(node), true, Matrix3x2D.Identity));
        }

        if (root.Children.Count == 0)
            return null;
        root.Measure();
        return root;
    }

    /// <summary>Finds the steps that an element's <c>in</c> attributes name.</summary>
    private readonly struct Inputs(Dictionary<string, int> names, int count)
    {
        internal int Get(SvgNode node, string attribute)
        {
            // What names nothing is the step before.
            int before = count > 0 ? count - 1 : SvgFilter.Source;
            return node.Get(attribute) switch
            {
                null => before,
                "SourceGraphic" or "BackgroundImage" or "BackgroundAlpha" or "FillPaint" or "StrokePaint" => SvgFilter.Source,
                "SourceAlpha" => SvgFilter.SourceAlpha,
                { } name => names.TryGetValue(name, out int step) ? step : before,
            };
        }
    }
}
