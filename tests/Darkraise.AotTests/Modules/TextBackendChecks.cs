using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Text.Portable;
using Darkraise.Text.FontCollections;

namespace Darkraise.AotTests.Modules;

internal static class TextBackendChecks
{
    internal static void Register(List<Check> checks)
    {
        checks.Add(new("Text/FontCollections", "a font is found by its family and for the characters a text needs", Find));
        checks.Add(new("Imaging/Text/Portable", "a letter is laid out and drawn where its outline is", Draw));
    }

    private static FontCollection Fonts() => new FontCollectionBuilder().Add(FontSamples.TrueType).Build();

    private static void Find(CheckContext context)
    {
        FontCollection fonts = Fonts();

        FontMatch? own = fonts.Match("noto sans"),
            other = fonts.Match("Arial", new FontRequest(700));
        int needed = fonts.MatchText("\u00E9\u4E00", "Noto Sans").Count;

        context.Require(own is { IsSubstitute: false, NeedsBold: false }, $"the family gives {own}");
        context.Require(other is { IsSubstitute: true, NeedsBold: true }, $"a missing family gives {other}");
        context.Require(needed == 1, $"the text needs {needed} fonts");
    }

    private static void Draw(CheckContext context)
    {
        const int Side = 128;
        var content = new TextContent
        {
            Kind = TextKind.Point,
            Text = "\u00E9",
            Style = new TextStyle
            {
                FontFamily = "Noto Sans",
                Weight = new FontWeight(400),
                SizePt = 100,
                Color = new ColorRgba(0, 0, 0, 255),
            },
        };
        byte[] pixels = new byte[Side * Side * 4];
        using ITextLayout layout = new PortableTextBackend(Fonts()).CreateLayout(content, 72);
        layout.RasterizeToBuffer(new RectI(0, 0, Side, Side), 1, pixels, TileFormat.Bgra8, default);

        // The outline lies from 5.5 to 51.3 across and is 77.6 high.
        int[] inked = [.. Enumerable.Range(0, Side * Side).Where(i => pixels[(i * 4) + 3] != 0)];
        context.Require(inked.Length > 0, "nothing is drawn");
        (int left, int right) = (inked.Min(i => i % Side), inked.Max(i => i % Side));
        int rows = inked.Max(i => i / Side) - inked.Min(i => i / Side) + 1;
        context.Require((left, right) == (5, 51), $"the letter lies from {left} to {right}");
        context.Require(rows is 78 or 79, $"the letter is {rows} high");
    }
}
