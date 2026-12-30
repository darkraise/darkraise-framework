using Darkraise.Imaging.Tests.Architecture;
using Darkraise.Web;
using Xunit;

namespace Darkraise.Tests.Web.Architecture;

// D1: Darkraise.Web references only the BCL, the renderer's modules (Css, Layout, Scripting), Darkraise.Text.Html, the
// image modules it decodes with (Codecs with its Pixels, Primitives and exceptions, Color, Resampling, Svg) and
// Darkraise.IO, and of Darkraise.Text.Fonts the sink through which the layout's measurer gives a text's outlines.
public sealed class WebLayeringTests
{
    private const string Web = "Darkraise.Web";

    private static readonly string[] Allowed =
    [
        Web,
        "Darkraise.Css",
        "Darkraise.Layout",
        "Darkraise.Graphics.Svg",
        "Darkraise.Scripting",
        "Darkraise.Text.Html",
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

    private const string OutlineSink = "Darkraise.Text.Fonts.IGlyphOutlineSink";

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
            if (referenced.FullName == OutlineSink)
                continue;
            if (!Allowed.Any(ns => In(referenced.Namespace ?? "<", ns)) && !CodecExceptions.Contains(referenced.FullName))
                convictions.Add($"{type.FullName} -> {referenced.FullName}");
        }

        Assert.True(convictions.Count == 0, string.Join("\n", convictions.Distinct().Order(StringComparer.Ordinal)));
    }

    private static bool In(string? ns, string root) =>
        ns is not null && (ns == root || ns.StartsWith(root + ".", StringComparison.Ordinal) || root == "<" && ns == "<");
}
