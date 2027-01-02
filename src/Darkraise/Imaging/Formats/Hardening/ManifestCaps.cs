using System.Text;
using System.Text.Json;
using Darkraise.Imaging;

namespace Darkraise.Imaging.Formats.Hardening;

// The doc 10 cap table's "manifest strings/vectors" row. These bound values that arrive already inside the
// manifest, so unlike the ZIP entry caps they are not the difference between bounded and unbounded — the
// 64 MiB manifest cap is the outer bound either way. What they buy is a typed, cap-naming rejection instead
// of a hostile file reaching the layer tree and being carried through every later edit and re-save.
//
// FormatCaps.PathPoints has NO call site here on purpose: M1's ShapeGeometry is Rectangle, Ellipse and Line
// only, none of which carries a point list. Adding a guard for it would be a check that cannot fire. It
// belongs with the path geometry that eventually ships, not here.
internal static class ManifestCaps
{
    internal static void CheckLayerName(string? name)
    {
        if (name is not null && name.Length > FormatCaps.LayerNameChars)
            throw new MalformedFileException(
                $"A layer name is {name.Length} chars, over the {FormatCaps.LayerNameChars}-char cap."
            );
    }

    internal static void CheckAlphaChannels(int channels)
    {
        if (channels > FormatCaps.AlphaChannels)
            throw new MalformedFileException(
                $"A document declares {channels} alpha channels, over the {FormatCaps.AlphaChannels} cap."
            );
    }

    internal static void CheckStyleRuns(int runs)
    {
        if (runs > FormatCaps.StyleRuns)
            throw new MalformedFileException($"A text layer declares {runs} style runs, over the {FormatCaps.StyleRuns} cap.");
    }

    internal static void CheckGradientStops(int colorStops, int alphaStops)
    {
        int stops = Math.Max(colorStops, alphaStops);
        if (stops > FormatCaps.GradientStops)
            throw new MalformedFileException($"A gradient declares {stops} stops, over the {FormatCaps.GradientStops} cap.");
    }

    internal static void CheckTextContentBytes(JsonElement? content) =>
        CheckPayload(content, FormatCaps.TextContentBytes, "A text layer's content");

    internal static void CheckUnknownParamBytes(JsonElement? payload) =>
        CheckPayload(payload, FormatCaps.UnknownParamBytes, "An unknown parameter payload");

    // Measured in UTF-8 bytes, matching how the payload is stored, not in UTF-16 chars — the same
    // distinction RotatingLog's byte cap draws, and it matters for any non-ASCII text content.
    private static void CheckPayload(JsonElement? payload, long cap, string what)
    {
        if (payload is not { } el || el.ValueKind == JsonValueKind.Undefined)
            return;
        long bytes = Encoding.UTF8.GetByteCount(el.GetRawText());
        if (bytes > cap)
            throw new MalformedFileException($"{what} is {bytes} bytes, over the {cap}-byte cap.");
    }
}
