using System.Text;
using Darkraise.Graphics.Svg;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Svg;
using Darkraise.Text.FontCollections;

namespace Darkraise.AotTests.Modules;

internal static class SvgDrawingChecks
{
    private const string Red = "255 0 0 255";
    private const string Clear = "0 0 0 0";

    internal static void Register(List<Check> checks)
    {
        checks.Add(new("Graphics/Svg", "A document past its limits is refused", Limits));
        checks.Add(new("Graphics/Svg/Syntax", "Numbers, transforms, paths and colours are read", Syntax));
        checks.Add(new("Graphics/Svg/Document", "Style sheets and copies apply", Document));
        checks.Add(new("Graphics/Svg/Scene", "Gradients, patterns, clips and markers are placed", Scene));
        checks.Add(new("Graphics/Svg/Rendering", "Groups, masks and blends mix", Rendering));
        checks.Add(new("Graphics/Svg/Filters", "Filter steps give their colours", Filters));
        checks.Add(new("Graphics/Svg/Text", "A text is set in a font of the collection", Text));
    }

    private static void Limits(CheckContext context)
    {
        var rasterizer = new SvgRasterizer(
            new SvgOptions
            {
                Fonts = new FontCollectionBuilder().Build(),
                Limits = new SvgLimits { MaxElements = 2 },
            }
        );
        bool isRefused = false;
        try
        {
            using PixelBuffer drawn = Draw("<rect/><rect/><rect/>", rasterizer);
        }
        catch (Darkraise.Imaging.ImageLimitExceededException)
        {
            isRefused = true;
        }

        context.Require(isRefused, "three elements were drawn");
    }

    private static void Syntax(CheckContext context) =>
        Require(
            context,
            "<path d=\"M0,0h1e1V10L0 10z\" transform=\"translate(5 5)scale(.5)\" fill=\"hsl(0,100%,50%)\"/>",
            (6, 6, Red),
            (12, 12, Clear)
        );

    private static void Document(CheckContext context) =>
        Require(
            context,
            "<style>#a .b{fill:red}</style><defs><g id=\"a\"><rect class=\"b\" width=\"5\" height=\"5\"/></g></defs><use href=\"#a\" x=\"10\"/>",
            (12, 2, Red),
            (2, 2, Clear)
        );

    private static void Scene(CheckContext context) =>
        Require(
            context,
            "<pattern id=\"p\" width=\"0.5\" height=\"1\"><rect width=\"5\" height=\"20\" fill=\"red\"/></pattern>"
                + "<clipPath id=\"c\"><rect width=\"20\" height=\"10\"/></clipPath>"
                + "<rect width=\"20\" height=\"20\" fill=\"url(#p)\" clip-path=\"url(#c)\"/>",
            (12, 5, Red),
            (7, 5, Clear),
            (12, 15, Clear)
        );

    private static void Rendering(CheckContext context) =>
        Require(
            context,
            "<mask id=\"m\"><rect width=\"10\" height=\"20\" fill=\"white\"/></mask>"
                + "<g mask=\"url(#m)\"><rect width=\"20\" height=\"20\" fill=\"yellow\"/>"
                + "<rect width=\"20\" height=\"20\" fill=\"magenta\" style=\"mix-blend-mode:multiply\"/></g>",
            (5, 5, Red),
            (15, 5, Clear)
        );

    private static void Filters(CheckContext context) =>
        Require(
            context,
            "<filter id=\"f\" x=\"0\" y=\"0\" width=\"1\" height=\"1\"><feFlood flood-color=\"red\"/>"
                + "<feOffset dx=\"10\"/><feComposite in2=\"SourceGraphic\" operator=\"in\"/></filter>"
                + "<rect width=\"20\" height=\"10\" filter=\"url(#f)\"/>",
            (15, 5, Red),
            (5, 5, Clear),
            (15, 15, Clear)
        );

    private static void Text(CheckContext context)
    {
        var rasterizer = new SvgRasterizer(
            new SvgOptions { Fonts = new FontCollectionBuilder().Add(FontSamples.TrueType).Build() }
        );
        using PixelBuffer drawn = Draw("<text y=\"18\" font-size=\"20\" fill=\"red\">AAA</text>", rasterizer);
        int inked = 0;
        for (int y = 0; y < drawn.Height; y++)
        {
            for (int x = 0; x < drawn.Width; x++)
                inked += drawn.GetRow(0, y)[(x * 4) + 3] > 128 ? 1 : 0;
        }

        context.Require(inked > 10, $"{inked} pixels are inked");
    }

    private static void Require(CheckContext context, string content, params (int X, int Y, string Colour)[] expected)
    {
        using PixelBuffer drawn = Draw(
            content,
            new SvgRasterizer(new SvgOptions { Fonts = new FontCollectionBuilder().Build() })
        );
        foreach ((int x, int y, string colour) in expected)
        {
            ReadOnlySpan<byte> pixel = drawn.GetRow(0, y).Slice(x * 4, 4);
            string found = $"{pixel[2]} {pixel[1]} {pixel[0]} {pixel[3]}";
            context.Require(found == colour, $"{x}, {y} is {found} and not {colour}");
        }
    }

    private static PixelBuffer Draw(string content, SvgRasterizer rasterizer)
    {
        byte[] document = Encoding.UTF8.GetBytes(
            $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"20\" height=\"20\">{content}</svg>"
        );
        SvgDocumentInfo info = SvgDocument.Read(document);
        return rasterizer.Rasterize(document, info, new SvgRasterRequest(new RectD(0, 0, 20, 20), 20, 20));
    }
}
