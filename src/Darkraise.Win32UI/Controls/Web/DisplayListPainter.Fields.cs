using System.Globalization;
using Darkraise.Layout.Painting;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;
using Color = Darkraise.Win32UI.Graphics.Color;
using CornerRadius = Darkraise.Win32UI.Graphics.CornerRadius;

namespace Darkraise.Win32UI.Controls.Web;

// The parts of form controls CSS does not draw, after Chromium's light and dark control themes (D14): check marks,
// radio dots, range tracks and thumbs, select arrows, progress and meter fills, colour swatches. The value text of
// fields and selects is drawn as runs after the item.
internal sealed partial class DisplayListPainter
{
    private static readonly Color LightAccent = new(0, 117, 255);
    private static readonly Color DarkAccent = new(153, 200, 255);
    private static readonly Color MeterGreen = new(16, 124, 16);
    private static readonly Color LightTrack = new(239, 239, 239);
    private static readonly Color DarkFill = new(59, 59, 59);

    private static readonly Color SwatchBorder = new(119, 119, 119);

    // The least contrast an accent has with the control it is drawn on (WCAG's for graphics).
    private const double AccentContrast = 3;

    private Color FieldFill(bool disabled) =>
        _dark ? DarkFill
        : disabled ? new Color(245, 245, 245, 173)
        : Color.White;

    private Color FieldBorder(bool disabled) =>
        (_dark, disabled) switch
        {
            (true, true) => new Color(98, 98, 98),
            (true, false) => new Color(133, 133, 133),
            (false, true) => new Color(118, 118, 118, 77),
            (false, false) => new Color(118, 118, 118),
        };

    private Color Mark(bool disabled) =>
        _dark ? DarkFill
        : disabled ? Color.White with { A = 153 }
        : Color.White;

    private Color TrackFill(bool disabled) =>
        (_dark, disabled) switch
        {
            (true, true) => new Color(54, 54, 54),
            (true, false) => DarkFill,
            (false, true) => LightTrack with { A = 77 },
            (false, false) => LightTrack,
        };

    private Color TrackBorder(bool disabled) =>
        _dark ? FieldBorder(disabled) : new Color(118, 118, 118, (byte)(disabled ? 77 : 128));

    // A disabled control shows no accent, the page's neither.
    private Color DisabledAccent(FormFieldKind kind) =>
        _dark ? new Color(117, 117, 117)
        : kind == FormFieldKind.Range ? new Color(203, 203, 203)
        : FieldBorder(disabled: true);

    private void PaintField(IDrawingContext context, FormFieldItem field)
    {
        DisplayRect r = Snap(field.Bounds);
        if (r.IsEmpty)
            return;
        _dark = field.UsesDarkScheme;
        Color accent =
            field.HasAccentColor ? ToColor(field.Accent)
            : _dark ? DarkAccent
            : LightAccent;
        if (field.IsDisabled)
            accent = DisabledAccent(field.Kind);
        else if (field.HasAccentColor)
            _dark = TakesDarkPalette(field, accent);
        switch (field.Kind)
        {
            case FormFieldKind.CheckBox:
                PaintCheckBox(context, Square(InWholePixels(r)), field, accent);
                break;
            case FormFieldKind.Radio:
                PaintRadio(context, Square(InWholePixels(r)), field, accent);
                break;
            case FormFieldKind.Range:
                PaintRange(context, r, field, accent);
                break;
            case FormFieldKind.Select:
                PaintArrow(context, r, ToColor(field.Accent), field.IsRightToLeft);
                break;
            case FormFieldKind.Progress:
                PaintBar(context, r, field.Value, accent, TrackBorder(disabled: false), field.IsRightToLeft);
                break;
            case FormFieldKind.Meter:
                PaintBar(
                    context,
                    r,
                    field.Value,
                    MeterFill(field.Level),
                    _dark ? new Color(133, 133, 133) : new Color(203, 203, 203),
                    field.IsRightToLeft
                );
                break;
            case FormFieldKind.Color:
                PaintSwatch(context, r, field.Text);
                break;
        }
    }

    // As Chromium does: a page's accent that would hardly show on its scheme's control puts the control in the other
    // scheme's palette, when it shows better there. A box that is only indeterminate keeps its own.
    private static bool TakesDarkPalette(FormFieldItem field, Color accent)
    {
        Color light;
        if (field.Kind is FormFieldKind.Range or FormFieldKind.Progress)
            light = LightTrack;
        else if (field.Kind is FormFieldKind.CheckBox or FormFieldKind.Radio && field.IsChecked)
            light = Color.White;
        else
            return field.UsesDarkScheme;
        double luminance = ColorHelper.GetLuminance(accent);
        double onLight = ColorHelper.GetContrastRatio(luminance, ColorHelper.GetLuminance(light));
        double onDark = ColorHelper.GetContrastRatio(luminance, ColorHelper.GetLuminance(DarkFill));
        return field.UsesDarkScheme
            ? onDark >= AccentContrast || onDark >= onLight
            : onLight < AccentContrast && onLight < onDark;
    }

    // Chromium's theme makes check boxes and radio buttons as many whole CSS pixels large as fit into their device pixels.
    private static DisplayRect InWholePixels(DisplayRect r)
    {
        const float rounding = 1 / 128f;
        return r with { Width = MathF.Floor(r.Width + rounding), Height = MathF.Floor(r.Height + rounding) };
    }

    // The largest square that fits, in the middle.
    private static DisplayRect Square(DisplayRect r)
    {
        float size = Math.Min(r.Width, r.Height);
        return new DisplayRect(r.X + (r.Width - size) / 2, r.Y + (r.Height - size) / 2, size, size);
    }

    // The fill of a check box and of a radio button stays this far inside its edge, which its border covers.
    private const float FillInset = 0.2f;

    private void PaintCheckBox(IDrawingContext context, DisplayRect r, FormFieldItem field, Color accent)
    {
        const float Radius = 2;
        float size = r.Width;
        float inside = Math.Max(0, size - 2 * FillInset);
        context.FillRoundedRect(r.X + FillInset, r.Y + FillInset, inside, inside, Radius, FieldFill(field.IsDisabled));
        if (!field.IsChecked && !field.IsIndeterminate)
        {
            // The radius is that of the border's middle.
            context.DrawRoundedRect(r.X, r.Y, size, size, Radius + 0.5f, FieldBorder(field.IsDisabled), 1);
            return;
        }
        context.FillRoundedRect(r.X, r.Y, size, size, Radius, accent);
        if (field.IsIndeterminate)
        {
            float height = size * 2 / 13;
            context.FillRoundedRect(
                r.X + size * 0.2f,
                r.Y + (size - height) / 2,
                size * 0.6f,
                height,
                height / 2,
                Mark(field.IsDisabled)
            );
            return;
        }
        using IPathBuilder mark = context.CreatePath();
        mark.MoveTo(r.X + size * 0.2f, r.Y + size * 0.5f);
        mark.LineTo(r.X + size * 0.4f, r.Y + size * 0.7f);
        mark.LineTo(r.X + size * 0.8f, r.Y + size * 0.2f);
        context.StrokePath(mark, Mark(field.IsDisabled), size * 0.16f);
    }

    private void PaintRadio(IDrawingContext context, DisplayRect r, FormFieldItem field, Color accent)
    {
        float size = r.Width;
        float inside = Math.Max(0, size - 2 * FillInset);
        context.FillEllipse(r.X + FillInset, r.Y + FillInset, inside, inside, FieldFill(field.IsDisabled));
        context.DrawEllipse(
            r.X + 0.5f,
            r.Y + 0.5f,
            Math.Max(0, size - 1),
            Math.Max(0, size - 1),
            field.IsChecked ? accent : FieldBorder(field.IsDisabled),
            1
        );
        if (field.IsChecked)
            context.FillEllipse(r.X + size * 0.2f, r.Y + size * 0.2f, size * 0.6f, size * 0.6f, accent);
    }

    private void PaintRange(IDrawingContext context, DisplayRect r, FormFieldItem field, Color accent)
    {
        DisplayRect thumb = FormFieldItem.RangeThumb(r, field.Value, field.IsRightToLeft);
        float track = Math.Min(8, r.Height);
        float trackX = r.X + 1;
        float trackWidth = Math.Max(0, r.Width - 2);
        float trackY = r.Y + (r.Height - track) / 2;
        float centre = thumb.X + thumb.Width / 2;
        context.FillRoundedRect(trackX, trackY, trackWidth, track, track / 2, TrackFill(field.IsDisabled));
        float trackEnd = trackX + trackWidth;
        if (field.IsRightToLeft)
        {
            if (trackEnd > centre)
                context.FillRoundedRect(centre, trackY, trackEnd - centre, track, track / 2, accent);
        }
        else if (centre > trackX)
            context.FillRoundedRect(trackX, trackY, centre - trackX, track, track / 2, accent);
        context.DrawRoundedRect(trackX, trackY, trackWidth, track, track / 2, TrackBorder(field.IsDisabled), 1);
        context.FillEllipse(thumb.X, thumb.Y, thumb.Width, thumb.Height, accent);
    }

    // Two device pixels thick at every scale, its middle at the start of one; the control's is on one or half way.
    private void PaintArrow(IDrawingContext context, DisplayRect r, Color color, bool isAtLeft)
    {
        float middle = MathF.Floor((r.Y + r.Height / 2) * _scale + 0.25f) / _scale;
        float right = isAtLeft ? r.X + 12 : r.Right - 4;
        using IPathBuilder arrow = context.CreatePath();
        arrow.MoveTo(right - 8, middle - 2);
        arrow.LineTo(right - 4, middle + 2);
        arrow.LineTo(right, middle - 2);
        context.StrokePath(arrow, color, 2 / _scale);
    }

    // Chromium's bar: half the element's height, centred, a pixel of border around a rounded track. A progress bar's fill
    // shows through its border; a meter's border is opaque.
    private void PaintBar(IDrawingContext context, DisplayRect r, float value, Color fill, Color border, bool isRightToLeft)
    {
        float top = Snap(r.Y + r.Height / 4);
        float height = Snap(r.Y + r.Height * 3 / 4) - top;
        if (height <= 0)
            return;
        float radius = height / 2;
        float line = Math.Max(1, MathF.Floor(_scale)) / _scale;
        uint state = context.SaveState();
        context.SetClipRoundedRect(r.X, top, r.Width, height, new CornerRadius(radius));
        context.FillRectangle(r.X, top, r.Width, height, TrackFill(disabled: false));
        float width = Math.Max(0, r.Width - 2 * line) * Math.Clamp(value, 0, 1);
        if (width > 0)
        {
            float filled = line + width + (value >= 1 ? line : 0);
            context.FillRectangle(isRightToLeft ? r.Right - filled : r.X, top, filled, height, fill);
        }
        context.RestoreState(state);
        context.DrawRoundedRect(r.X, top, r.Width, height, radius, border, line);
    }

    private Color MeterFill(GaugeLevel level) =>
        level switch
        {
            GaugeLevel.Optimum => _dark ? new Color(116, 179, 116) : MeterGreen,
            GaugeLevel.Suboptimum => _dark ? new Color(242, 200, 18) : new Color(255, 185, 0),
            _ => _dark ? new Color(233, 143, 109) : new Color(216, 59, 1),
        };

    private void PaintSwatch(IDrawingContext context, DisplayRect r, string? value)
    {
        Color color = Color.Black;
        if (
            value is { Length: 7 }
            && value[0] == '#'
            && int.TryParse(value.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb)
        )
            color = new Color((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        // Chromium's swatch: 2 px in at the sides and 4 px above and below, with a border of whole device pixels, a pixel wide.
        float line = Math.Max(1, MathF.Floor(_scale)) / _scale;
        DisplayRect swatch = Snap(
            new DisplayRect(r.X + 2, r.Y + 4, Math.Max(2 * line, r.Width - 4), Math.Max(2 * line, r.Height - 8))
        );
        context.FillRectangle(swatch.X, swatch.Y, swatch.Width, swatch.Height, SwatchBorder);
        float width = swatch.Width - 2 * line;
        float height = swatch.Height - 2 * line;
        if (width > 0 && height > 0)
            context.FillRectangle(swatch.X + line, swatch.Y + line, width, height, color);
    }
}
