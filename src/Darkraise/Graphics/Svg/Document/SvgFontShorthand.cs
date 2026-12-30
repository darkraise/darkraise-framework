// Origin: https://github.com/linebender/svgtypes/blob/v0.15.3/src/font.rs
// Version: svgtypes 0.15.3, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Graphics.Svg.Syntax;

namespace Darkraise.Graphics.Svg.Document;

/// <summary>Takes the <c>font</c> property apart.</summary>
internal static class SvgFontShorthand
{
    internal static List<(string Name, string Value)>? Parse(string text)
    {
        var reader = new SvgReader(text);
        reader.SkipSpaces();
        var parts = new List<(string, string)>();
        for (int i = 0; i < 4; i++)
        {
            int before = reader.Position;
            string word = reader.TakeName().ToString();
            string? property = word switch
            {
                "normal" => "",
                "small-caps" => "font-variant",
                "italic" or "oblique" => "font-style",
                "bold" or "bolder" or "lighter" => "font-weight",
                "100" or "200" or "300" or "400" or "500" or "600" or "700" or "800" or "900" => "font-weight",
                "ultra-condensed" or "extra-condensed" or "condensed" or "semi-condensed" => "font-stretch",
                "semi-expanded" or "expanded" or "extra-expanded" or "ultra-expanded" => "font-stretch",
                _ => null,
            };
            if (property is null)
            {
                reader.Position = before;
                break;
            }

            if (property.Length > 0)
                parts.Add((property, word));
            reader.SkipSpaces();
        }

        int start = reader.Position;
        if (char.IsAsciiDigit(reader.Current))
        {
            if (!reader.TryReadLength(out _))
                return null;
        }
        else if (!IsSizeName(reader.TakeName()))
        {
            return null;
        }

        parts.Add(("font-size", reader.Since(start).ToString()));
        reader.SkipSpaces();
        if (reader.TryTake('/'))
        {
            if (!reader.TryReadLength(out _))
                return null;
            reader.SkipSpaces();
        }

        if (reader.AtEnd)
            return null;
        parts.Add(("font-family", reader.Rest.ToString()));
        return parts;
    }

    private static bool IsSizeName(ReadOnlySpan<char> name) =>
        name is "xx-small" or "x-small" or "small" or "medium" or "large" or "x-large" or "xx-large" or "larger" or "smaller";
}
