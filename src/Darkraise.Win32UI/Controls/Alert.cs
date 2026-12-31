namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Inline status banner with a colored border, title, and description.
/// Mirrors the web template's <c>&lt;Alert&gt;</c> with five semantic
/// variants — Default, Destructive, Success, Warning, Info — each
/// resolving its border / icon-tint color from <see cref="ThemeTokens"/>.
/// </summary>
public class Alert : Panel
{
    // design-system.md §8 / feedback.md Alert anatomy: 16px leading variant glyph.
    private const float IconSize = 16f;
    private const float TitleRowHeight = 20f; // pre-existing title row box height (unchanged by this recipe)

    private SemanticVariant _variant = SemanticVariant.Default;

    public Alert()
    {
        ShowBorder = true;
        Padding = new Padding(Tokens.SpacingLg, Tokens.SpacingMd);
        Layout = new StackLayout(Orientation.Vertical, Tokens.SpacingXs);
    }

    public SemanticVariant Variant
    {
        get => _variant;
        set
        {
            _variant = value;
            InvalidateBoxStyle();
        }
    }

    private string _title = "";
    private string _description = "";

    public string Title
    {
        get => _title;
        set
        {
            if (_title == value)
                return;
            _title = value;
            Invalidate();
            RequestHostLayout(); // the title row contributes to the measured height
        }
    }

    public string Description
    {
        get => _description;
        set
        {
            if (_description == value)
                return;
            _description = value;
            Invalidate();
            RequestHostLayout(); // the description's wrapped height drives MeasureOverride
        }
    }

    protected override BoxStyle ComputeBoxStyle()
    {
        var (bg, border) = VariantColors();
        return new BoxStyle
        {
            Background = bg,
            BorderColor = border,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusLg),
        };
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        float textX = contentArea.X;
        float textW = contentArea.Width;

        // §3.4: the fixed glyph (Info/Success/Warning/Destructive only — Default and Accent stay
        // icon-free per feedback.md's variants table) leads the text column; title/body stay neutral
        // regardless, so hue never depends on text contrast.
        if (_variant.FixedGlyph() is { } icon && _variant.Colors(Tokens) is { } set)
        {
            float iconY = contentArea.Y + (TitleRowHeight - IconSize) / 2f;
            IconPainter.Stroke(ctx, icon, contentArea.X, iconY, IconSize, ThemeTokens.SubtleForegroundFor(set));
            float reserve = IconSize + Tokens.SpacingMd;
            textX += reserve;
            textW -= reserve;
        }

        float y = contentArea.Y;
        if (!string.IsNullOrEmpty(Title))
        {
            ctx.DrawText(
                Title,
                Tokens.FontFamily,
                Tokens.FontSizeMd,
                fontStyle: 1,
                Tokens.Foreground,
                textX,
                y,
                textW,
                TitleRowHeight,
                hAlign: 0,
                vAlign: 1
            );
            y += 22;
        }
        if (!string.IsNullOrEmpty(Description))
        {
            ctx.DrawText(
                Description,
                Tokens.FontFamily,
                Tokens.FontSizeSm,
                fontStyle: 0,
                Tokens.ForegroundMuted,
                textX,
                y,
                textW,
                contentArea.Height - (y - contentArea.Y),
                hAlign: 0,
                wordWrap: true
            );
        }
    }

    public override Layout.Size MeasureOverride(Layout.Size available)
    {
        if (HasExplicitWidth && HasExplicitHeight)
            return new Layout.Size(AuthoredWidth, AuthoredHeight);

        int effectiveWidth =
            HasExplicitWidth ? AuthoredWidth
            : available.Width < int.MaxValue / 2 ? System.Math.Max(available.Width, 240)
            : 240;
        int titleH = string.IsNullOrEmpty(Title) ? 0 : 22;
        int iconReserve = _variant.FixedGlyph() is not null ? (int)System.MathF.Ceiling(IconSize + Tokens.SpacingMd) : 0;
        int descH = 0;
        if (!string.IsNullOrEmpty(Description))
        {
            // The description wraps, so reserve its true wrapped height at the
            // content width rather than a fixed single line — otherwise a
            // multi-line description is clipped at the bottom. The leading icon (when present)
            // narrows the wrap column exactly as it narrows the paint column above.
            float wrapWidth = System.Math.Max(effectiveWidth - InflateByBoxInsets(default).Width - iconReserve, 1);
            var (_, dh) = ThemeRenderer.MeasureText(Description, Tokens.FontSizeSm, maxWidth: wrapWidth, wordWrap: true);
            descH = (int)System.Math.Ceiling(dh);
        }
        // The border takes its share of the box too; leaving it out cuts the last line's descenders.
        int h = InflateByBoxInsets(new Layout.Size(0, titleH + descH)).Height;
        return new Layout.Size(effectiveWidth, HasExplicitHeight ? AuthoredHeight : h);
    }

    // §3.4 subtle fill: variant Base @14% (α36), a single translucent BoxStyle.Background that the
    // renderer paints straight source-over whatever sits beneath the box — algebraically
    // Color.Lerp(host, variant.Base, 36/255f) (Task 3.3's equivalence), just expressed directly since
    // Alert's box needs only the one fill layer. Border (unchanged from before this task) is the
    // variant's own Base. Default (no ColorSet) stays fully neutral.
    private (Color Background, Color Border) VariantColors() =>
        _variant.Colors(Tokens) is { } set ? (set.Base.WithAlpha(36), set.Base) : (Tokens.Surface1, Tokens.Border);
}
