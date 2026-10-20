using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Darkraise.Imaging.Text;
using Darkraise.Win32UI.Graphics.Direct2D;

namespace Darkraise.Win32UI.Imaging;

// Builds an IDWriteTextLayout from a TextContent (doc 07 §Layout build): a base IDWriteTextFormat from
// TextStyle (alignment incl. justify, word wrapping by kind, optional uniform line height), then per-run
// range overrides for family/weight/style/size. Baseline shift, per-run color, and tracking are not DWrite
// range properties and are handled elsewhere (renderer / character-spacing); see the task report.
internal sealed class TextLayoutBuilder
{
    private const string DefaultLocale = "en-us";
    private const double PointsPerInch = 72.0;

    // Point text has no box height; a large finite extent stands in for "unbounded".
    private const float UnboundedExtent = 1_000_000f;

    private readonly IDWriteFactory _factory;

    public TextLayoutBuilder(IDWriteFactory factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        _factory = factory;
    }

    public IDWriteTextLayout Build(TextContent content, double ppi)
    {
        ArgumentNullException.ThrowIfNull(content);
        var style = content.Style;
        float fontSizeDip = FontSizeDip(style.SizePt, ppi);

        int hr = _factory.CreateTextFormat(
            style.FontFamily,
            0, // NULL collection ⇒ system font collection (Segoe UI resolves here)
            style.Weight.Value,
            ToNativeStyle(style.Style),
            (int)DWRITE_FONT_STRETCH.Normal,
            fontSizeDip,
            DefaultLocale,
            out var format
        );
        Marshal.ThrowExceptionForHR(hr);
        try
        {
            Marshal.ThrowExceptionForHR(format.SetTextAlignment(ToNativeAlignment(style.Alignment)));
            Marshal.ThrowExceptionForHR(
                format.SetWordWrapping(
                    content.Kind == TextKind.Paragraph ? DWRITE_WORD_WRAPPING.Wrap : DWRITE_WORD_WRAPPING.NoWrap
                )
            );
            if (style.LineHeightFactor is double factor)
            {
                float lineSpacing = (float)(fontSizeDip * factor);
                // Baseline at 80% of the line box is DirectWrite's conventional default for uniform spacing.
                Marshal.ThrowExceptionForHR(
                    format.SetLineSpacing(DWriteConstants.LineSpacingUniform, lineSpacing, lineSpacing * 0.8f)
                );
            }

            // Point text gets a zero-width box with wrapping off: DirectWrite aligns each line to that box's start,
            // centre or end, all at x = 0, which is the anchor. A wide stand-in box would put centred and
            // right-aligned lines half or all of its width away from the anchor.
            (float maxWidth, float maxHeight) =
                content.Kind == TextKind.Paragraph
                    ? ((float)content.BoxSize.Width, (float)content.BoxSize.Height)
                    : (0f, UnboundedExtent);

            int lhr = _factory.CreateTextLayout(
                content.Text,
                (uint)content.Text.Length,
                format,
                maxWidth,
                maxHeight,
                out var layout
            );
            Marshal.ThrowExceptionForHR(lhr);
            try
            {
                ApplyRunOverrides(layout, content, ppi);
            }
            catch
            {
                ((ComObject)(object)layout).FinalRelease();
                throw;
            }
            return layout;
        }
        finally
        {
            ((ComObject)(object)format).FinalRelease();
        }
    }

    private static void ApplyRunOverrides(IDWriteTextLayout layout, TextContent content, double ppi)
    {
        foreach (var run in content.Runs)
        {
            if (run.LengthUtf16 <= 0)
                continue;
            var range = new DWRITE_TEXT_RANGE((uint)run.StartUtf16, (uint)run.LengthUtf16);
            var o = run.Overrides;
            if (o.FontFamily is string family)
                Marshal.ThrowExceptionForHR(layout.SetFontFamilyName(family, range));
            if (o.Weight is FontWeight weight)
                Marshal.ThrowExceptionForHR(layout.SetFontWeight_Layout(weight.Value, range));
            if (o.Style is FontStyle fontStyle)
                Marshal.ThrowExceptionForHR(layout.SetFontStyle_Layout(ToNativeStyle(fontStyle), range));
            if (o.SizePt is double sizePt)
                Marshal.ThrowExceptionForHR(layout.SetFontSize_Layout(FontSizeDip(sizePt, ppi), range));
        }
    }

    // Font size in the layout's DIP space, chosen so 1 DIP == 1 document pixel at the document's ppi
    // (a point is 1/72 inch). Rendering at scale 1.0 with pixelsPerDip 1.0 then hits document resolution.
    private static float FontSizeDip(double sizePt, double ppi) => (float)(sizePt * ppi / PointsPerInch);

    private static int ToNativeStyle(FontStyle style) =>
        style switch
        {
            FontStyle.Italic => 2, // DWRITE_FONT_STYLE_ITALIC
            FontStyle.Oblique => 1, // DWRITE_FONT_STYLE_OBLIQUE
            _ => 0, // DWRITE_FONT_STYLE_NORMAL
        };

    private static DWRITE_TEXT_ALIGNMENT ToNativeAlignment(TextAlignment alignment) =>
        alignment switch
        {
            TextAlignment.Center => DWRITE_TEXT_ALIGNMENT.Center,
            TextAlignment.Right => DWRITE_TEXT_ALIGNMENT.Trailing,
            TextAlignment.Justify => DWRITE_TEXT_ALIGNMENT.Justified,
            _ => DWRITE_TEXT_ALIGNMENT.Leading,
        };
}
