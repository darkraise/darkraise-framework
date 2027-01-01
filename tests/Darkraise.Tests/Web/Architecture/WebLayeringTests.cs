using Darkraise.Imaging.Tests.Architecture;
using Darkraise.Web;
using Xunit;

namespace Darkraise.Tests.Web.Architecture;

// D1: Darkraise.Web references only the BCL, the renderer's modules (Css, Layout, Scripting), Darkraise.Text.Html, the
// image modules it decodes with (Codecs with its Pixels, Primitives and exceptions, Color, Resampling, Svg) and
// Darkraise.IO, of Darkraise.Text.Fonts the sink through which the layout's measurer gives a text's outlines, and of
// Darkraise.Text.Unicode the direction of a character, by which a form sends dirname. The canvas and its paint are what
// the font module draws colour glyphs with.
public sealed class WebLayeringTests
{
    private const string Web = "Darkraise.Web";

    private static readonly string[] Allowed =
    [
        Web,
        "Darkraise.Css",
        "Darkraise.Layout",
        "Darkraise.Graphics.Svg",
        "Darkraise.Graphics.Text",
        "Darkraise.Scripting",
        "Darkraise.Text.Fonts",
        "Darkraise.Text.Html",
        "Darkraise.Text.Shaping",
        "Darkraise.Imaging.Codecs",
        "Darkraise.Imaging.Color",
        "Darkraise.Imaging.Resampling",
        "Darkraise.Imaging.Svg",
        "Darkraise.Imaging.Pixels",
        "Darkraise.Imaging.Primitives",
        "Darkraise.IO",
        "System",
        "Microsoft",
        "<",
    ];

    private static readonly HashSet<string?> AllowedTypes =
    [
        "Darkraise.Graphics.Canvas",
        "Darkraise.Graphics.GraphicsLimits",
        "Darkraise.Graphics.GraphicsPath",
        "Darkraise.Graphics.Paint",
        "Darkraise.Graphics.PathVerb",
        "Darkraise.Graphics.SolidPaint",
        "Darkraise.Text.Unicode.BidiClass",
        "Darkraise.Text.Unicode.BidiDirection",
        "Darkraise.Text.Unicode.GraphemeEnumerator",
        "Darkraise.Text.Unicode.Graphemes",
        "Darkraise.Text.Unicode.TextRange",
        "Darkraise.Text.Unicode.UnicodeProperties",
        "Darkraise.Text.Unicode.UnicodeScript",
        "Darkraise.Text.Unicode.Utf16",
    ];

    // The codec module's documented failures, which live in the imaging root namespace.
    private static readonly HashSet<string?> CodecExceptions =
    [
        "Darkraise.Imaging.ImagingException",
        "Darkraise.Imaging.FileFormatException",
        "Darkraise.Imaging.UnsupportedFormatException",
        "Darkraise.Imaging.CodecUnavailableException",
    ];

    [Fact]
    public void Web_references_only_the_renderer_html_images_and_io()
    {
        Type[] module = [.. typeof(WebPage).Assembly.GetTypes().Where(type => In(type.Namespace, Web))];
        Assert.NotEmpty(module);

        var convictions = new List<string>();
        foreach (Type type in module)
        foreach (Type referenced in IlTypeReferences.WithSignatures(type))
        {
            if (referenced.Assembly != typeof(WebPage).Assembly)
                continue;
            if (AllowedTypes.Contains(referenced.FullName))
                continue;
            if (!Allowed.Any(ns => In(referenced.Namespace ?? "<", ns)) && !CodecExceptions.Contains(referenced.FullName))
                convictions.Add($"{type.FullName} -> {referenced.FullName}");
        }

        Assert.True(convictions.Count == 0, string.Join("\n", convictions.Distinct().Order(StringComparer.Ordinal)));
    }

    private static bool In(string? ns, string root) =>
        ns is not null && (ns == root || ns.StartsWith(root + ".", StringComparison.Ordinal) || root == "<" && ns == "<");
}
