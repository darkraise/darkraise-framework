using System.Text;
using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Svg;

namespace Darkraise.AotTests.Modules;

internal static class SvgChecks
{
    private const string Document =
        "<?xml version=\"1.0\"?><!DOCTYPE svg [<!ENTITY e \"x\">]>"
        + "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"2in\" viewBox=\"0 0 96 48\">"
        + "<title>t</title><rect width=\"10\" height=\"10\"/><text>a</text></svg>";

    internal static void Register(List<Check> checks)
    {
        checks.Add(
            new("Imaging/Svg", "SvgDocument reads a document's size and elements and lists what a rasteriser does not draw", Read)
        );
    }

    private static void Read(CheckContext context)
    {
        SvgDocumentInfo info = SvgDocument.Read(Encoding.UTF8.GetBytes(Document));
        context.Require(info.Width == 192 && info.Height == 96, $"intrinsic size {info.Width}x{info.Height}, not 192x96");
        context.Require(info.ViewBox is { Width: 96, Height: 48 }, "the viewBox was not read");
        context.Require(
            info.ElementNames.SequenceEqual(["svg", "title", "rect", "text"]),
            $"elements [{string.Join(", ", info.ElementNames)}]"
        );
        string[] missing = [.. info.UnsupportedBy(new RectOnly())];
        context.Require(missing.SequenceEqual(["text"]), $"unsupported [{string.Join(", ", missing)}], not [text]");
        SvgRasterRequest whole = SvgRasterRequest.Whole(info, 64);
        context.Require(whole.Width == 64 && whole.Height == 32, $"Whole gives {whole.Width}x{whole.Height}, not 64x32");
        context.Require(
            Throws<MalformedFileException>(() => SvgDocument.Read("<html/>"u8.ToArray())),
            "a root that is not svg was read"
        );
    }

    private static bool Throws<T>(Action action)
        where T : Exception
    {
        try
        {
            action();
            return false;
        }
        catch (T)
        {
            return true;
        }
    }

    private sealed class RectOnly : ISvgRasterizer
    {
        public IReadOnlySet<string> SupportedElements { get; } =
            new HashSet<string>(StringComparer.Ordinal) { "svg", "title", "rect" };

        public PixelBuffer Rasterize(
            ReadOnlyMemory<byte> document,
            SvgDocumentInfo info,
            SvgRasterRequest request,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();
    }
}
