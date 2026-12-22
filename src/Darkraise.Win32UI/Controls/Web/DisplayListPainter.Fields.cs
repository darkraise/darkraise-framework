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

    private Color FieldBackground => _dark ? DarkFill : Color.White;

    private Color FieldBorder => _dark ? new Color(133, 133, 133) : new Color(118, 118, 118);

    private Color TrackFill => _dark ? DarkFill : LightTrack;

    private Color TrackBorder => _dark ? new Color(133, 133, 133) : new Color(118, 118, 118, 128);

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
            accent = Faded(FieldBorder);
        else if (field.HasAccentColor)
            _dark = TakesDarkPalette(field, accent);
        switch (field.Kind)
        {
            case FormFieldKind.CheckBox:
                PaintCheckBox(context, r, field.IsChecked, accent, field.IsDisabled);
                break;
            case FormFieldKind.Radio:
                PaintRadio(context, r, field.IsChecked, accent, field.IsDisabled);
                break;
            case FormFieldKind.Range:
                PaintRange(context, r, field.Value, accent, field.IsDisabled);
                break;
            case FormFieldKind.Select:
                PaintArrow(context, r, ToColor(field.Accent));
                break;
            case FormFieldKind.Progress:
                PaintBar(context, r, field.Value, accent, TrackBorder);
                break;
            case FormFieldKind.Meter:
                PaintBar(
                    context,
                    r,
                    field.Value,
                    MeterFill(field.Level),
                    _dark ? new Color(133, 133, 133) : new Color(203, 203, 203)
                );
                break;
            case FormFieldKind.Color:
                PaintSwatch(context, r, field.Text);
                break;
        }
    }

    // As Chromium does: a page's accent that would hardly show on its scheme's control puts the control in the other
    // scheme's palette, when it shows better there.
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

    private static Color Faded(Color color) => color with { A = (byte)(color.A * 0.45f) };

    private void PaintCheckBox(IDrawingContext context, DisplayRect r, bool isChecked, Color accent, bool disabled)
    {
        var corners = new CornerRadius(2, 2, 2, 2);
        if (!isChecked)
        {
            context.FillRoundedRect(r.X, r.Y, r.Width, r.Height, corners, disabled ? Faded(FieldBackground) : FieldBackground);
            context.DrawRoundedRect(r.X, r.Y, r.Width, r.Height, corners, disabled ? Faded(FieldBorder) : FieldBorder, 1);
            return;
        }
        context.FillRoundedRect(r.X, r.Y, r.Width, r.Height, corners, accent);
        using IPathBuilder mark = context.CreatePath();
        mark.MoveTo(r.X + r.Width * 0.22f, r.Y + r.Height * 0.52f);
        mark.LineTo(r.X + r.Width * 0.42f, r.Y + r.Height * 0.72f);
        mark.LineTo(r.X + r.Width * 0.78f, r.Y + r.Height * 0.3f);
        context.StrokePath(mark, FieldBackground, Math.Max(1.5f, r.Width / 6.5f), 0, 1);
    }

    private void PaintRadio(IDrawingContext context, DisplayRect r, bool isChecked, Color accent, bool disabled)
    {
        float size = Math.Min(r.Width, r.Height);
        float x = r.X + (r.Width - size) / 2;
        float y = r.Y + (r.Height - size) / 2;
        if (!isChecked)
        {
            context.FillEllipse(x, y, size, size, disabled ? Faded(FieldBackground) : FieldBackground);
            context.DrawEllipse(x + 0.5f, y + 0.5f, size - 1, size - 1, disabled ? Faded(FieldBorder) : FieldBorder, 1);
            return;
        }
        float ring = Math.Max(1, size * 0.15f);
        float dot = size * 0.3f;
        context.FillEllipse(x, y, size, size, accent);
        context.FillEllipse(x + ring, y + ring, size - 2 * ring, size - 2 * ring, FieldBackground);
        context.FillEllipse(x + dot, y + dot, size - 2 * dot, size - 2 * dot, accent);
    }

    private void PaintRange(IDrawingContext context, DisplayRect r, float value, Color accent, bool disabled)
    {
        float thumb = Math.Min(16, r.Height);
        float track = Math.Min(8, r.Height);
        float trackX = r.X + 1;
        float trackWidth = Math.Max(0, r.Width - 2);
        float trackY = r.Y + (r.Height - track) / 2;
        float centre = r.X + thumb / 2 + Math.Clamp(value, 0, 1) * Math.Max(0, r.Width - thumb);
        context.FillRoundedRect(trackX, trackY, trackWidth, track, track / 2, disabled ? Faded(TrackFill) : TrackFill);
        if (centre > trackX)
            context.FillRoundedRect(trackX, trackY, centre - trackX, track, track / 2, accent);
        context.DrawRoundedRect(trackX, trackY, trackWidth, track, track / 2, disabled ? Faded(TrackBorder) : TrackBorder, 1);
        context.FillEllipse(centre - thumb / 2, r.Y + (r.Height - thumb) / 2, thumb, thumb, accent);
    }

    private static void PaintArrow(IDrawingContext context, DisplayRect r, Color color)
    {
        float middle = r.Y + r.Height / 2;
        float right = r.Right - 4;
        using IPathBuilder arrow = context.CreatePath();
        arrow.MoveTo(right - 8, middle - 2);
        arrow.LineTo(right - 4, middle + 2);
        arrow.LineTo(right, middle - 2);
        context.StrokePath(arrow, color, 1.5f, 0, 1);
    }

    // Chromium's bar: half the element's height, centred, a pixel of border around a rounded track. A progress bar's fill
    // shows through its border; a meter's border is opaque.
    private void PaintBar(IDrawingContext context, DisplayRect r, float value, Color fill, Color border)
    {
        float top = Snap(r.Y + r.Height / 4);
        float height = Snap(r.Y + r.Height * 3 / 4) - top;
        if (height <= 0)
            return;
        float radius = height / 2;
        float line = Math.Max(1, MathF.Floor(_scale)) / _scale;
        uint state = context.SaveState();
        context.SetClipRoundedRect(r.X, top, r.Width, height, new CornerRadius(radius));
        context.FillRectangle(r.X, top, r.Width, height, TrackFill);
        float width = Math.Max(0, r.Width - 2 * line) * Math.Clamp(value, 0, 1);
        if (width > 0)
            context.FillRectangle(r.X, top, line + width + (value >= 1 ? line : 0), height, fill);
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

    private static void PaintSwatch(IDrawingContext context, DisplayRect r, string? value)
    {
        Color color = Color.Black;
        if (
            value is { Length: 7 }
            && value[0] == '#'
            && int.TryParse(value.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb)
        )
            color = new Color((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        // Chromium's swatch: a pixel of border inside 2 px at its sides and 4 px above and below.
        float x = r.X + 2;
        float y = r.Y + 4;
        float width = Math.Max(2, r.Width - 4);
        float height = Math.Max(2, r.Height - 8);
        context.FillRectangle(x, y, width, height, SwatchBorder);
        context.FillRectangle(x + 1, y + 1, width - 2, height - 2, color);
    }
}
