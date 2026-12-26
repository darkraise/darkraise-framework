using Darkraise.Graphics;
using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Serving;
using Darkraise.Imaging.Tests.Architecture;
using Xunit;

namespace Darkraise.Tests.Graphics;

/// <summary>
/// <c>Darkraise.Graphics</c> names only the BCL, <c>Darkraise.IO</c>, itself, the engine's pixel buffers and primitives, and
/// the file-format failures (vector canvas plan D1).
/// </summary>
public sealed class GraphicsLayeringTests
{
    private const string Graphics = "Darkraise.Graphics";
    private const string Text = "Darkraise.Graphics.Text";

    private static readonly Type[] Failures =
    [
        typeof(FileFormatException),
        typeof(MalformedFileException),
        typeof(UnsupportedFormatException),
        typeof(ImageLimitExceededException),
    ];

    [Fact]
    public void The_module_names_only_the_layers_below_it()
    {
        Type[] types =
        [
            .. typeof(GraphicsPath).Assembly.GetTypes().Where(type => In(type.Namespace, Graphics) && !In(type.Namespace, Text)),
        ];
        Assert.Contains(typeof(GraphicsPath), types);
        Assert.Contains(types, type => type.Namespace == Graphics + ".Rasterization");

        string[] convictions = [.. types.SelectMany(Convictions).Distinct().Order(StringComparer.Ordinal)];

        Assert.True(convictions.Length == 0, string.Join("\n", convictions));
    }

    // Text draws through the canvas, and the canvas knows nothing of fonts. Fonts hold pictures of glyphs as PNG files.
    [Fact]
    public void Text_names_the_canvas_the_fonts_the_shaper_and_the_png_codec_besides()
    {
        Type[] types = [.. typeof(GraphicsPath).Assembly.GetTypes().Where(type => In(type.Namespace, Text))];
        Assert.NotEmpty(types);

        string[] convictions =
        [
            .. types
                .SelectMany(type => IlTypeReferences.WithSignatures(type).Select(referenced => (type, referenced)))
                .Where(pair =>
                    !MayName(pair.referenced)
                    && !In(pair.referenced.Namespace, Text)
                    && !In(pair.referenced.Namespace, "Darkraise.Text.Fonts")
                    && !In(pair.referenced.Namespace, "Darkraise.Text.Shaping")
                    && pair.referenced.Namespace is not ("Darkraise.Imaging.Codecs" or "Darkraise.Imaging.Codecs.Png")
                )
                .Select(pair => $"{pair.type.FullName} -> {pair.referenced.FullName}")
                .Distinct(),
        ];

        Assert.True(convictions.Length == 0, string.Join("\n", convictions));
    }

    [Fact]
    public void A_type_that_names_the_engine_is_convicted() => Assert.NotEmpty(Convictions(typeof(ImageServer)));

    private static IEnumerable<string> Convictions(Type type) =>
        IlTypeReferences
            .WithSignatures(type)
            .Where(referenced => !MayName(referenced))
            .Select(referenced => $"{type.FullName} -> {referenced.FullName}");

    private static bool MayName(Type type) =>
        !In(type.Namespace, "Darkraise")
        || (In(type.Namespace, Graphics) && !In(type.Namespace, Text))
        || type.Namespace is "Darkraise.IO" or "Darkraise.Imaging.Primitives"
        || type.Namespace == typeof(PixelBuffer).Namespace
        || Failures.Contains(type);

    private static bool In(string? ns, string root) =>
        ns is not null && (ns == root || ns.StartsWith(root + ".", StringComparison.Ordinal));
}
