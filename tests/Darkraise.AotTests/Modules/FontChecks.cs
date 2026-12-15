using Darkraise.IO;
using Darkraise.Text.Fonts;

namespace Darkraise.AotTests.Modules;

internal static class FontChecks
{
    internal static void Register(List<Check> checks)
    {
        checks.Add(new("Text/Fonts", "a TrueType font loads and describes itself", Describe));
        checks.Add(new("Text/Fonts/Sfnt", "a CFF font gives its metrics, vertical ones included, and its characters", Measure));
    }

    private static void Describe(CheckContext context)
    {
        FontFace face = FontFile.Load(FontSamples.TrueType).Faces[0];
        using IByteSource source = ByteSource.FromMemory(FontSamples.TrueType);
        FontInfo info = FontFile.ReadInfoAsync(source).GetAwaiter().GetResult()[0];

        context.Require(face.Format == FontFormat.TrueType, $"the format is {face.Format}");
        context.Require(face.GlyphCount == 7, $"the font has {face.GlyphCount} glyphs");
        context.Require(face.Names.FullName == "Noto Sans Regular", $"the full name is {face.Names.FullName}");
        context.Require(info.Names.PostScriptName == "NotoSans-Regular", $"the name is {info.Names.PostScriptName}");
        context.Require(info.Style == face.Style, $"the description's style is {info.Style}, the face's {face.Style}");
        context.Require(face.GetGlyphName(6) == "eacute", $"glyph 6 is named {face.GetGlyphName(6)}");
        context.Require(face.Warnings.Count == 0, $"the font loaded with {face.Warnings.Count} warnings");
    }

    private static void Measure(CheckContext context)
    {
        FontInstance instance = FontFile.Load(FontSamples.VerticalCff).Faces[0].DefaultInstance;

        context.Require(instance.Metrics.Ascender == 1160, $"the ascender is {instance.Metrics.Ascender}");
        context.Require(instance.GetAdvanceWidth(1) == 608, $"glyph 1 is {instance.GetAdvanceWidth(1)} wide");
        context.Require(instance.GetAdvanceHeight(1) == 1000, $"glyph 1 is {instance.GetAdvanceHeight(1)} high");
        context.Require(instance.GetTopSideBearing(1) == 147, $"glyph 1's bearing is {instance.GetTopSideBearing(1)}");
        ushort glyph = 0;
        bool mapped = instance.Face.CharacterMap is { } map && map.TryGetGlyph(0x3042, out glyph);
        context.Require(mapped && glyph == 3, $"U+3042 is glyph {glyph}");
        context.Require(instance.GetVerticalOrigin(1) == 880, $"glyph 1's origin is {instance.GetVerticalOrigin(1)}");
    }
}
