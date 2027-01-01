using System.Globalization;
using Darkraise.Layout.Painting;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout.Restyling;

// A display list as lines of text, one per item, with everything a painter reads of it.
internal static class DisplayDump
{
    internal static List<string> Of(DisplayList list) =>
        [
            string.Create(
                CultureInfo.InvariantCulture,
                $"{list.ScrollX} {list.ScrollY} {list.ScrollWidth} {list.ScrollHeight} {list.UsesDarkScheme}"
            ),
            .. list.Items.Select(item => $"{Name(item.Element)} {item.GetType().Name} {Of(item)}"),
        ];

    private static string Name(HtmlElement? element) => element is null ? "-" : $"{element.LocalName}#{element.Id}";

    private static string Of(DisplayItem item) =>
        item switch
        {
            FillItem i => Join(i.Bounds, i.Radii, i.Color),
            BorderItem i => Join(i.Bounds, i.Radii, i.Top, i.Right, i.Bottom, i.Left, i.IsOutline),
            BoxShadowItem i => Join(i.Bounds, i.Radii, i.OffsetX, i.OffsetY, i.Blur, i.Spread, i.Color, i.IsInset, i.IsBoxOpaque),
            GradientItem i => Join(
                i.Bounds,
                i.Radii,
                i.Tile,
                i.Gradient.Kind,
                i.RepeatX,
                i.RepeatY,
                string.Join(',', i.Gradient.Stops)
            ),
            ImageItem i => Join(
                i.Source,
                i.Destination,
                i.Clip,
                i.IsBackground,
                i.ClipRadii,
                i.RepeatX,
                i.Interpolation,
                i.AltColor
            ),
            TextRunItem i => Join(
                i.Text,
                i.Font,
                i.X,
                i.Baseline,
                string.Join(',', i.Advances),
                i.Color,
                string.Join(',', i.Shadows)
            ),
            DecorationItem i => Join(i.Bounds, i.Style, i.Color, string.Join(',', i.Shadows)),
            MarkerItem i => Join(i.Bounds, i.Shape, i.Color),
            FormFieldItem i => Join(
                i.Kind,
                i.Bounds,
                i.Accent,
                i.HasAccentColor,
                i.UsesDarkScheme,
                i.IsChecked,
                i.IsDisabled,
                i.Text
            ),
            PushClipItem i => Join(
                i.Bounds,
                i.Radii,
                string.Join(' ', i.Shape?.Outlines.SelectMany(outline => outline) ?? []),
                i.Shape?.IsEvenOdd
            ),
            PushScrollItem i => Join(i.Viewport, i.Radii, i.ScrollX, i.ScrollY, i.ScrollWidth, i.ScrollHeight, i.UsesDarkScheme),
            PushOpacityItem i => Join(i.Opacity),
            PushTransformItem i => Join(i.Transform),
            _ => "",
        };

    private static string Join(params object?[] parts) =>
        string.Join('|', parts.Select(part => Convert.ToString(part, CultureInfo.InvariantCulture)));
}
