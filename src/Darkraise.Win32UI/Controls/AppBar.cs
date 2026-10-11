namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>
/// In-content application bar: an optional <see cref="Leading"/> slot, a self-painted
/// <see cref="Title"/> and <see cref="Subtitle"/>, an optional centered <see cref="Center"/>
/// slot, and a right-aligned <see cref="Trailing"/> slot, on a header surface with a 1px
/// bottom hairline. Unlike <see cref="WindowTitleBar"/> it carries no window chrome — use it
/// as a page/content header (e.g. the top region of an <see cref="AppShell"/>).
/// </summary>
public class AppBar : ContainerControl
{
    private const int DefaultHeight = 48;
    private const int DefaultWidth = 360;

    private Control? _leading;
    private Control? _center;
    private Control? _trailing;
    private string _title = "";
    private string _subtitle = "";
    private float _textLeft; // computed in ArrangeChildren, consumed by OnPaintContent
    private float _textRight;

    public AppBar() => UsesBoxModel = true;

    /// <summary>Left-aligned slot (e.g. a back button or brand icon). Replaces any prior leading control.</summary>
    public Control? Leading
    {
        get => _leading;
        set
        {
            if (ReferenceEquals(_leading, value))
                return;
            if (_leading is not null)
                Remove(_leading);
            _leading = value;
            if (_leading is not null)
                Add(_leading);
            PerformLayout();
        }
    }

    /// <summary>Centered slot (e.g. a search box or segmented control). Replaces any prior center control.</summary>
    public Control? Center
    {
        get => _center;
        set
        {
            if (ReferenceEquals(_center, value))
                return;
            if (_center is not null)
                Remove(_center);
            _center = value;
            if (_center is not null)
                Add(_center);
            PerformLayout();
        }
    }

    /// <summary>Right-aligned slot (e.g. actions or an avatar). Replaces any prior trailing control.</summary>
    public Control? Trailing
    {
        get => _trailing;
        set
        {
            if (ReferenceEquals(_trailing, value))
                return;
            if (_trailing is not null)
                Remove(_trailing);
            _trailing = value;
            if (_trailing is not null)
                Add(_trailing);
            PerformLayout();
        }
    }

    /// <summary>Primary heading text, painted after the leading slot.</summary>
    public string Title
    {
        get => _title;
        set
        {
            if (_title == value)
                return;
            _title = value ?? "";
            Invalidate();
        }
    }

    /// <summary>Secondary muted line under the title.</summary>
    public string Subtitle
    {
        get => _subtitle;
        set
        {
            if (_subtitle == value)
                return;
            _subtitle = value ?? "";
            Invalidate();
        }
    }

    protected override BoxStyle ComputeBoxStyle() =>
        new()
        {
            Background = Tokens.SurfaceHeader,
            BorderColor = Tokens.BorderSubtle,
            BorderThickness = new BorderThickness(0, 0, 0, 1),
        };

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        InvalidateBoxStyle();
    }

    // Title/Subtitle do NOT affect child placement (Leading is left, Trailing is right, Center is
    // bar-centered), so their setters are paint-only and the reserved text span is computed in
    // ArrangeChildren.
    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        if (string.IsNullOrEmpty(_title) && string.IsNullOrEmpty(_subtitle))
            return;
        float availW = MathF.Max(0, _textRight - _textLeft);
        if (availW <= 0)
            return;

        // Bold by intent, not a >= 600 threshold check — must stay equal to the weight this
        // draw call actually renders (measure and draw share one style flag), or the title's
        // reserved span clips the glyph tail.
        const int titleStyle = 1;
        if (string.IsNullOrEmpty(_subtitle))
        {
            if (!string.IsNullOrEmpty(_title))
                ctx.DrawText(
                    _title,
                    Tokens.FontFamily,
                    Tokens.FontSizeMd,
                    titleStyle,
                    Tokens.Foreground,
                    _textLeft,
                    contentArea.Y,
                    availW,
                    contentArea.Height,
                    hAlign: 0,
                    vAlign: 1
                );
        }
        else
        {
            const int titleH = 18;
            const int subH = 16;
            float top = contentArea.Y + (contentArea.Height - (titleH + subH)) / 2f;
            if (!string.IsNullOrEmpty(_title))
                ctx.DrawText(
                    _title,
                    Tokens.FontFamily,
                    Tokens.FontSizeMd,
                    titleStyle,
                    Tokens.Foreground,
                    _textLeft,
                    top,
                    availW,
                    titleH,
                    hAlign: 0,
                    vAlign: 1
                );
            ctx.DrawText(
                _subtitle,
                Tokens.FontFamily,
                Tokens.FontSizeSm,
                0,
                Tokens.ForegroundMuted,
                _textLeft,
                top + titleH,
                availW,
                subH,
                hAlign: 0,
                vAlign: 1
            );
        }
    }

    public override Size MeasureOverride(Size available) =>
        new(
            HasExplicitWidth ? AuthoredWidth
                : available.Width < int.MaxValue / 2 ? available.Width
                : DefaultWidth,
            HasExplicitHeight ? AuthoredHeight : DefaultHeight
        );

    /// <summary>
    /// Suppress the base <see cref="ContainerControl.PerformLayout"/> that would fill every child to the
    /// full bar bounds. The bar manages all slot placement explicitly in <see cref="ArrangeChildren"/>.
    /// </summary>
    public override void PerformLayout()
    {
        if (Width <= 0 || Height <= 0)
            return;
        ArrangeChildren(Width, Height);
    }

    private void ArrangeChildren(int width, int height)
    {
        int h = height;
        int inset = Tokens.SpacingMd;
        int gap = Tokens.SpacingMd;

        // Trailing: right-aligned, vertically centered. A zero-measured child falls back to a
        // square (matching Leading) so an unmeasured slot control stays visible, not collapsed.
        int rightEdge = width - inset;
        if (_trailing is { } tr)
        {
            var d = tr.Measure(new Size(width, h));
            int tw = d.Width > 0 ? d.Width : h;
            int th = Math.Min(d.Height > 0 ? d.Height : h, h);
            int tx = Math.Max(inset, rightEdge - tw);
            int aw = Math.Min(tw, width - inset - tx); // never overrun the right inset on a narrow bar
            tr.ArrangeOverride(new Rectangle(tx, (h - th) / 2, aw, th));
            rightEdge = tx - gap;
        }

        // Leading: left-aligned, vertically centered.
        int leftEdge = inset;
        if (_leading is { } ld)
        {
            var d = ld.Measure(new Size(width, h));
            int lw = d.Width > 0 ? d.Width : h;
            int lh = Math.Min(d.Height > 0 ? d.Height : h, h);
            ld.ArrangeOverride(new Rectangle(leftEdge, (h - lh) / 2, lw, lh));
            leftEdge += lw + gap;
        }

        // Center: centered in the bar, clamped so it never overruns leading/trailing.
        if (_center is { } ce)
        {
            var d = ce.Measure(new Size(width, h));
            int avail = Math.Max(0, rightEdge - leftEdge);
            int cw = Math.Min(d.Width > 0 ? d.Width : avail, avail);
            int ch = Math.Min(d.Height > 0 ? d.Height : h, h);
            int cx = Math.Clamp((width - cw) / 2, leftEdge, Math.Max(leftEdge, rightEdge - cw));
            ce.ArrangeOverride(new Rectangle(cx, (h - ch) / 2, cw, ch));
            _textRight = cx - gap;
        }
        else
        {
            _textRight = rightEdge;
        }
        _textLeft = leftEdge;
    }
}
