using System.Numerics;
using Darkraise.Css;
using Darkraise.Css.Values;
using Darkraise.Text.Html.Core;

namespace Darkraise.Layout.Painting;

// border-image (CSS Backgrounds 3 §5): nine parts of a picture, each a clip, a transform and the whole picture, which every
// host draws already.
internal sealed partial class DisplayListBuilder
{
    // The pictures of one box; past it the parts that repeat are stretched.
    private const int MaxBorderPictures = 2048;

    private static readonly CssProperty BorderImageSource = CssProperties.Find("border-image-source")!;
    private static readonly CssProperty BorderImageSlice = CssProperties.Find("border-image-slice")!;
    private static readonly CssProperty BorderImageWidth = CssProperties.Find("border-image-width")!;
    private static readonly CssProperty BorderImageOutset = CssProperties.Find("border-image-outset")!;
    private static readonly CssProperty BorderImageRepeat = CssProperties.Find("border-image-repeat")!;

    // One axis of a part: where its pictures start, how far apart they are, how large and how many.
    private readonly record struct Row(float Start, float Step, float Size, int Count);

    // Paints the picture in place of the border; false where there is none, or its size is not known.
    private bool PaintBorderImage(HtmlElement? element, ComputedStyle style, DisplayRect rect, BoxEdges border)
    {
        CssValue source = style.Get(BorderImageSource);
        if (source is not (CssUrl or CssGradient))
            return false;
        float ratio = (float)style.Lengths.DevicePixelRatio;
        float[] edges = [border.Top, border.Right, border.Bottom, border.Left];
        float[] outsets = [.. Sides(style.Get(BorderImageOutset)).Select((value, i) => Length(value, style, edges[i], 0))];
        DisplayRect area = OnDevicePixels(rect.Inflate(outsets[0], outsets[1], outsets[2], outsets[3]), ratio);
        if (area.IsEmpty)
            return true;
        (float Width, float Height) size = (area.Width, area.Height);
        if (source is CssUrl url)
        {
            if (
                _context.BackgroundSizes?.Invoke(url, element ?? _layout.Root?.Element) is not { Width: > 0, Height: > 0 } natural
            )
                return false;
            ImageSize shown = natural.Of(url);
            size = (shown.Width, shown.Height);
        }
        if (source is CssGradient { Stops.Count: var stops })
            _context.Step(stops);
        DisplayItem? picture = source switch
        {
            CssUrl file => new ImageItem(
                element,
                file.Address,
                new DisplayRect(0, 0, size.Width, size.Height),
                new DisplayRect(0, 0, size.Width, size.Height),
                style.Interpolation()
            )
            {
                IsBackground = true,
                Sheet = file.Sheet,
            },
            CssGradient gradient when GradientResolver.Resolve(gradient, style, size.Width, size.Height) is { } resolved =>
                new GradientItem(
                    element,
                    new DisplayRect(0, 0, size.Width, size.Height),
                    default,
                    new DisplayRect(0, 0, size.Width, size.Height),
                    resolved
                ),
            _ => null,
        };
        if (picture is null)
            return true;
        // All the parts share them.
        if (picture is GradientItem { Gradient.Stops.Count: var held })
            Take((long)held * BytesPerStop);

        IReadOnlyList<CssValue> slices = Items(style.Get(BorderImageSlice));
        bool fills = slices[^1] is CssKeyword { Name: "fill" };
        if (fills)
            slices = [.. slices.Take(slices.Count - 1)];
        // In CSS pixels of the picture, from its edges, also where an image-set() gives each several of its own (Chrome).
        float[] cuts =
        [
            .. Sides(slices)
                .Select(
                    (value, i) =>
                    {
                        float whole = i % 2 == 0 ? size.Height : size.Width;
                        var numeric = (CssNumeric)value;
                        double cut =
                            numeric.Kind == CssNumericKind.Number
                                ? numeric.Resolve(style.Lengths, 0)
                                : numeric.Resolve(style.Lengths, whole);
                        return (float)Math.Clamp(cut, 0, whole);
                    }
                ),
        ];
        float[] widths =
        [
            .. Sides(style.Get(BorderImageWidth))
                .Select(
                    (value, i) =>
                        value is CssKeyword ? cuts[i] : Length(value, style, edges[i], i % 2 == 0 ? area.Height : area.Width)
                ),
        ];
        float shrink = Math.Min(1, Math.Min(area.Height / (widths[0] + widths[2]), area.Width / (widths[1] + widths[3])));
        if (shrink < 1)
            for (int i = 0; i < 4; i++)
                widths[i] *= shrink;
        for (int i = 0; i < 4; i++)
            widths[i] = MathF.Round(widths[i] * ratio, MidpointRounding.AwayFromZero) / ratio;

        (float top, float right, float bottom, float left) = (widths[0], widths[1], widths[2], widths[3]);
        (float cutTop, float cutRight, float cutBottom, float cutLeft) = (cuts[0], cuts[1], cuts[2], cuts[3]);
        (float innerWidth, float innerHeight) = (Math.Max(0, area.Width - left - right), Math.Max(0, area.Height - top - bottom));
        float middleWidth = size.Width - cutLeft - cutRight;
        float middleHeight = size.Height - cutTop - cutBottom;
        IReadOnlyList<CssValue> repeats = Items(style.Get(BorderImageRepeat));
        string repeatX = ((CssKeyword)repeats[0]).Name;
        string repeatY = ((CssKeyword)repeats[^1]).Name;
        int pictures = 0;

        (float X, float Y) inner = (area.X + left, area.Y + top);
        (float X, float Y) end = (area.Right - right, area.Bottom - bottom);
        (float X, float Y) cutEnd = (size.Width - cutRight, size.Height - cutBottom);
        Row One(float start, float extent) => new(start, 0, extent, 1);

        Part(new(0, 0, cutLeft, cutTop), One(area.X, left), One(area.Y, top));
        Part(new(cutEnd.X, 0, cutRight, cutTop), One(end.X, right), One(area.Y, top));
        Part(new(cutEnd.X, cutEnd.Y, cutRight, cutBottom), One(end.X, right), One(end.Y, bottom));
        Part(new(0, cutEnd.Y, cutLeft, cutBottom), One(area.X, left), One(end.Y, bottom));
        float scaleTop = cutTop > 0 ? top / cutTop : 0;
        float scaleBottom = cutBottom > 0 ? bottom / cutBottom : 0;
        float scaleLeft = cutLeft > 0 ? left / cutLeft : 0;
        float scaleRight = cutRight > 0 ? right / cutRight : 0;
        Part(new(cutLeft, 0, middleWidth, cutTop), RowOf(repeatX, inner.X, innerWidth, middleWidth * scaleTop), One(area.Y, top));
        Part(
            new(cutLeft, cutEnd.Y, middleWidth, cutBottom),
            RowOf(repeatX, inner.X, innerWidth, middleWidth * scaleBottom),
            One(end.Y, bottom)
        );
        Part(
            new(0, cutTop, cutLeft, middleHeight),
            One(area.X, left),
            RowOf(repeatY, inner.Y, innerHeight, middleHeight * scaleLeft)
        );
        Part(
            new(cutEnd.X, cutTop, cutRight, middleHeight),
            One(end.X, right),
            RowOf(repeatY, inner.Y, innerHeight, middleHeight * scaleRight)
        );
        if (fills)
            Part(
                new(cutLeft, cutTop, middleWidth, middleHeight),
                RowOf(repeatX, inner.X, innerWidth, middleWidth * Scale(scaleTop, scaleBottom)),
                RowOf(repeatY, inner.Y, innerHeight, middleHeight * Scale(scaleLeft, scaleRight))
            );
        return true;

        static float Scale(float first, float second) =>
            first > 0 ? first
            : second > 0 ? second
            : 1;

        void Part(DisplayRect from, Row x, Row y)
        {
            if (from.IsEmpty || !(x.Size > 0) || !(y.Size > 0) || x.Count == 0 || y.Count == 0)
                return;
            if ((long)x.Count * y.Count > MaxBorderPictures - pictures)
                (x, y) = (Stretched(x), Stretched(y));
            (float scaleX, float scaleY) = (x.Size / from.Width, y.Size / from.Height);
            // Those that repeat are cut at the ends of the part.
            var whole = new DisplayRect(x.Start, y.Start, x.Size, y.Size);
            bool isCut = x.Count > 1 || y.Count > 1;
            if (isCut)
            {
                (float partWidth, float partHeight) = (x.Count > 1 ? innerWidth : x.Size, y.Count > 1 ? innerHeight : y.Size);
                whole = new DisplayRect(x.Count > 1 ? inner.X : x.Start, y.Count > 1 ? inner.Y : y.Start, partWidth, partHeight);
                Add(new PushClipItem(element, whole, default));
            }
            for (int j = 0; j < y.Count; j++)
            for (int i = 0; i < x.Count; i++)
            {
                _context.Step(1);
                pictures++;
                (float atX, float atY) = (x.Start + i * x.Step, y.Start + j * y.Step);
                DisplayRect shown = OnDevicePixels(new DisplayRect(atX, atY, x.Size, y.Size), ratio);
                // One that is thinner than a pixel and has others beside it may have none of its own.
                if (shown.IsEmpty)
                    continue;
                Add(new PushClipItem(element, shown, default));
                Add(
                    new PushTransformItem(
                        element,
                        new Matrix3x2(scaleX, 0, 0, scaleY, atX - from.X * scaleX, atY - from.Y * scaleY)
                    )
                );
                Add(picture);
                _items.Add(PopItem.Instance);
                _items.Add(PopItem.Instance);
            }
            if (isCut)
                _items.Add(PopItem.Instance);
        }

        static Row Stretched(Row row) => row.Count == 1 ? row : new(row.Start, 0, row.Step * (row.Count - 1) + row.Size, 1);
    }

    private static Row RowOf(string repeat, float start, float extent, float tile)
    {
        if (repeat == "stretch" || !(tile > 0) || !(extent > 0))
            return new(start, 0, extent, 1);
        switch (repeat)
        {
            case "round":
                int fitting = (int)Math.Clamp(MathF.Floor(extent / tile + 0.5f), 1, MaxBorderPictures + 1);
                return new(start, extent / fitting, extent / fitting, fitting);
            case "space":
                int whole = (int)Math.Min(MathF.Floor(extent / tile + 0.001f), MaxBorderPictures + 1);
                float gap = Math.Max(0, (extent - whole * tile) / (whole + 1));
                return new(start + gap, tile + gap, tile, whole);
            default:
                // One stands in the middle.
                float before = (extent - tile) / 2;
                int beside = (int)Math.Min(MathF.Ceiling(Math.Max(0, before) / tile - 0.001f), MaxBorderPictures);
                return new(start + before - beside * tile, tile, tile, 2 * beside + 1);
        }
    }

    private static float Length(CssValue value, ComputedStyle style, float border, float percentOf) =>
        value is CssNumeric numeric
            ? (float)
                Math.Max(
                    0,
                    numeric.Kind == CssNumericKind.Number
                        ? numeric.Resolve(style.Lengths, 0) * border
                        : numeric.Resolve(style.Lengths, percentOf)
                )
            : 0;

    private static IReadOnlyList<CssValue> Items(CssValue value) => value is CssValueList list ? list.Items : [value];

    private static List<CssValue> Sides(CssValue value) => Sides(Items(value));

    private static List<CssValue> Sides(IReadOnlyList<CssValue> values) => CssShorthands.Box([.. values]);
}
