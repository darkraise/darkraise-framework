using System.Numerics;
using Darkraise.Css;
using Darkraise.Text.Html.Core;

namespace Darkraise.Layout.Painting;

/// <summary>
/// The frame the text of a vertical line is painted in: a group turned by 90 degrees to the right, in which x runs down the page
/// along the line and y from the tops of the letters, at the right of the page, to their feet. Runs, decorations, shadows and
/// highlights are in it what they are on a horizontal line.
/// </summary>
internal static class TurnedText
{
    // From the frame to the page.
    internal static Matrix3x2 Matrix { get; } = new(0, 1, -1, 0, 0, 0);

    // Exchanges x and y, and turns nothing that is the same seen in a mirror: for what looks to the right in vertical-lr.
    internal static Matrix3x2 Mirrored { get; } = new(0, 1, 1, 0, 0, 0);

    internal static DisplayRect FromPage(DisplayRect rect) => new(rect.Y, -rect.Right, rect.Height, rect.Width);

    internal static DisplayRect ToPage(DisplayRect rect) => new(-rect.Bottom, rect.X, rect.Height, rect.Width);

    // Shadows fall the same way on the page whichever way the text runs.
    internal static IReadOnlyList<TextShadow> FromPage(IReadOnlyList<TextShadow> shadows) =>
        shadows.Count == 0
            ? shadows
            : [.. shadows.Select(shadow => shadow with { OffsetX = shadow.OffsetY, OffsetY = -shadow.OffsetX })];

    /// <summary>
    /// The padding, border and corners a fragment of an inline box has on a vertical line, without those of the sides that are
    /// on other lines.
    /// </summary>
    internal static (BoxEdges Border, BoxEdges Padding, BoxRadii Radii) EdgesOf(
        BoxSides sides,
        BoxEdges border,
        BoxEdges padding,
        BoxRadii radii
    )
    {
        if ((sides & BoxSides.Left) == 0)
            (border, padding, radii) = (
                border with
                {
                    Top = 0,
                },
                padding with
                {
                    Top = 0,
                },
                radii with
                {
                    TopLeft = default,
                    TopRight = default,
                }
            );
        if ((sides & BoxSides.Right) == 0)
            (border, padding, radii) = (
                border with
                {
                    Bottom = 0,
                },
                padding with
                {
                    Bottom = 0,
                },
                radii with
                {
                    BottomLeft = default,
                    BottomRight = default,
                }
            );
        return (border, padding, radii);
    }

    /// <summary>
    /// The side that the text of a style has its underline on: outside the letters, in Japanese and Korean over them, and an
    /// overline then on the other side. That of sideways text is where it is on a horizontal line.
    /// </summary>
    internal static LineSide SideOf(ComputedStyle style, HtmlElement? element, LayoutContext context)
    {
        if (style.Keyword(FlowProperties.TextOrientation) == "sideways")
            return LineSide.Foot;
        for (HtmlElement? e = element; e is not null; e = FlatTree.Parent(e))
        {
            context.Step(1);
            if (e.GetAttributeValue("lang") is { } language)
                return HasLineOver(language) ? LineSide.Over : LineSide.Under;
        }
        return LineSide.Under;
    }

    // As Chrome, by the script a language tag names, or else by the one its language is written in.
    private static bool HasLineOver(string tag)
    {
        string[] parts = tag.Split(['-', '_'], 3);
        string script = parts is [_, { Length: 4 }, ..] ? parts[1] : parts[0];
        return script.ToLowerInvariant() is "ja" or "ko" or "jpan" or "kore" or "hira" or "kana" or "hrkt" or "hang";
    }

    /// <summary>
    /// Where a line beside the letters begins, in device pixels below the baseline. Chrome counts from the middle of the
    /// letters: half the font's size and a pixel on.
    /// </summary>
    /// <param name="isOverline">Whether it is an overline and not an underline.</param>
    /// <param name="side">The side of the underline.</param>
    /// <param name="font">The text's font.</param>
    /// <param name="height">How thick the line is.</param>
    /// <param name="offset">How much further away an underline is moved.</param>
    internal static float TopOf(bool isOverline, LineSide side, FontInfo font, float height, float offset)
    {
        float ratio = font.DevicePixelRatio;
        float ascent = MathF.Round(font.Ascent * ratio);
        float letters = ascent + MathF.Round(font.Descent * ratio);
        float half = font.Size * ratio / 2;
        return (isOverline, side) switch
        {
            (true, LineSide.Under) => MathF.Floor(letters / 2) - MathF.Ceiling(letters / 2) - ascent - height,
            (true, LineSide.Over) => MathF.Floor(letters / 2 + half + 1) - ascent,
            (false, LineSide.Under) => MathF.Floor(letters / 2 + half + 1) - ascent + offset,
            _ => MathF.Floor(letters / 2 - half - 1) - ascent - height - offset,
        };
    }
}

internal enum LineSide : byte
{
    Under,
    Over,

    // At the baseline, under the feet of the letters.
    Foot,
}
