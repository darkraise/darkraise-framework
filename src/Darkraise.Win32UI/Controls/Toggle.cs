namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Single on/off button (different shape than <see cref="ToggleSwitch"/>
/// which is the iOS-style slider). Mirrors the web template's
/// <c>&lt;Toggle&gt;</c> — button-shaped pill that highlights when
/// pressed. Typical use: text-formatting toolbars (B / I / U).
/// </summary>
public class Toggle : Control
{
    public Toggle()
    {
        UsesBoxModel = true;
        Focusable = true;
        Cursor = CursorType.Hand;
    }

    // actions.md: "Tab focuses; Space and Enter toggle."
    protected override bool ActivatesOnEnter => true;
    protected override bool ActivatesOnSpace => true;

    private string _text = "";
    private IconKind? _icon;
    private float _iconSize = 16f;

    public string Text
    {
        get => _text;
        set
        {
            if (_text == value)
                return;
            _text = value;
            Invalidate();
            RequestHostLayout(); // measured width tracks the label
        }
    }

    /// <summary>Optional icon. With no <see cref="Text"/> the toggle renders as a square icon button.</summary>
    public IconKind? Icon
    {
        get => _icon;
        set
        {
            if (_icon == value)
                return;
            _icon = value;
            Invalidate();
            RequestHostLayout(); // icon presence switches between square and labelled measure paths
        }
    }

    /// <summary>Icon edge length in pixels.</summary>
    public float IconSize
    {
        get => _iconSize;
        set
        {
            if (_iconSize == value)
                return;
            _iconSize = value;
            Invalidate();
            RequestHostLayout(); // measured width reserves the icon edge length
        }
    }

    // Horizontal breathing room added around hosted content wider than the square floor.
    private const int ContentSlack = 16;

    private Control? _content;

    /// <summary>
    /// Optional hosted content rendered inside the button pill, taking precedence over
    /// <see cref="Text"/>/<see cref="Icon"/>. Hosted as a display-only visual node (clicks toggle the
    /// button, not the content). When it is a <see cref="Swap"/>, the toggle drives the swap's
    /// <see cref="Swap.IsOn"/> so a click animates it — e.g. a sun/moon theme button.
    /// </summary>
    public Control? Content
    {
        get => _content;
        set
        {
            if (ReferenceEquals(_content, value))
                return;
            _content?.Dispose();
            _content = value;
            if (value is not null)
            {
                value.IsVisualNode = true;
                value.IsHitTestVisible = false; // clicks must reach the Toggle, not the inner content
                value.Focusable = false; // the Toggle owns focus
                value.Visible = true;
                value.OwnerWindow = OwnerWindow ?? FindOwnerWindow();
                if (value is ContainerControl cc)
                    ContainerControl.PropagateVisualMode(cc);
                if (value is Swap swap)
                    swap.IsOn = _isOn; // align to the current state (snaps; first frame isn't animated)
            }
            RequestHostLayout();
            Invalidate();
        }
    }

    private bool _isOn;
    public bool IsOn
    {
        get => _isOn;
        set
        {
            if (_isOn == value)
                return;
            _isOn = value;
            if (_content is Swap swap)
                swap.IsOn = value; // drive the hosted swap one-way so it animates with the toggle
            IsOnChanged?.Invoke(value);
            InvalidateBoxStyle();
        }
    }

    public event System.Action<bool>? IsOnChanged;

    protected override BoxStyle ComputeBoxStyle()
    {
        // actions.md Toggle states: checked follows the §3.4 binary rule (solid Primary + its
        // hover/pressed steps); unchecked stays transparent at rest and only ever picks up a
        // neutral wash on hover/press — never SelectionFill, which is reserved for list items.
        // The unchecked wash resolves host-relatively (§3.1/§6): the old hardcoded
        // Surface1/Surface2 pair was the BASE-host recipe stamped onto every host.
        var background = IsOn
            ? (
                IsPressed ? Tokens.Primary.Pressed
                : IsHovered ? Tokens.Primary.Hover
                : Tokens.Primary.Base
            )
            : (
                IsPressed ? Tokens.PressStepFor(HostSurface)
                : IsHovered ? Tokens.HoverStepFor(HostSurface)
                : Color.Transparent
            );

        return new BoxStyle
        {
            Background = background,
            // Every state — checked and unchecked — is fill-only: the States table's Unchecked/Rest
            // row is the only one to spell out "no border", and the rest of the table stays silent
            // rather than reintroducing one for hover/pressed or the checked column.
            BorderColor = null,
            BorderWidth = 0f,
            Radius = new CornerRadius(Tokens.RadiusButton),
            FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null,
        };
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        // Hosted content (e.g. a Swap) owns the visual and supersedes Text/Icon.
        if (_content is not null)
        {
            RenderHostedContent(ctx, contentArea);
            return;
        }

        bool hasText = !string.IsNullOrEmpty(Text);
        // actions.md: checked glyphs stay Primary.Foreground throughout. Unchecked, a text label
        // reads at full Foreground even at rest, but a bare icon starts ForegroundMuted and only
        // climbs to Foreground on hover/press — the rest glyph must never be Primary/Foreground-full
        // strength before it means something.
        Color fg =
            IsOn ? Tokens.Primary.Foreground
            : hasText ? Tokens.Foreground
            : IsHovered || IsPressed ? Tokens.Foreground
            : Tokens.ForegroundMuted;

        // Icon-only: a square icon toggle, glyph centred.
        if (Icon is { } iconOnly && !hasText)
        {
            float ix = contentArea.X + (contentArea.Width - IconSize) / 2f;
            float iy = contentArea.Y + (contentArea.Height - IconSize) / 2f;
            IconPainter.Stroke(ctx, iconOnly, ix, iy, IconSize, fg);
            return;
        }

        if (!hasText)
            return;

        // Text, optionally with a leading icon.
        float textX = contentArea.X;
        int hAlign = 1; // centred when text-only (unchanged from the original)
        if (Icon is { } icon)
        {
            float iy = contentArea.Y + (contentArea.Height - IconSize) / 2f;
            IconPainter.Stroke(ctx, icon, contentArea.X + 8, iy, IconSize, fg);
            textX = contentArea.X + 8 + IconSize + 6;
            hAlign = 0;
        }
        ctx.DrawText(
            Text,
            Tokens.FontFamily,
            Tokens.FontSizeSm,
            fontStyle: 1,
            fg,
            textX,
            contentArea.Y,
            Icon is null ? contentArea.Width : contentArea.Right - textX,
            contentArea.Height,
            hAlign: hAlign,
            vAlign: 1
        );
    }

    // Render the hosted content centred in the pill. Drawn via VisualTreeRenderer because the
    // content is a non-child visual node; a hosted Swap self-invalidates through its OwnerWindow
    // (whole-window repaint) as it animates, so this re-runs each frame with no extra plumbing.
    private void RenderHostedContent(IDrawingContext ctx, Rectangle contentArea)
    {
        var content = _content!;
        content.IsVisualNode = true;
        content.OwnerWindow ??= OwnerWindow ?? FindOwnerWindow();

        var size = content.Measure(new Layout.Size(contentArea.Width, contentArea.Height));
        int cw = Math.Min(contentArea.Width, Math.Max(1, size.Width));
        int ch = Math.Min(contentArea.Height, Math.Max(1, size.Height));
        content.ArrangeOverride(new Rectangle(0, 0, cw, ch));

        float x = contentArea.X + (contentArea.Width - cw) / 2f;
        float y = contentArea.Y + (contentArea.Height - ch) / 2f;
        var st = ctx.SaveState();
        ctx.Translate(x, y);
        VisualTreeRenderer.Render(content, ctx, cw, ch);
        ctx.RestoreState(st);
    }

    protected internal override void OnClick()
    {
        base.OnClick();
        IsOn = !IsOn;
    }

    protected internal override void OnMouseEnter()
    {
        base.OnMouseEnter();
        InvalidateBoxStyle();
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        InvalidateBoxStyle();
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        InvalidateBoxStyle();
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        InvalidateBoxStyle();
    }

    public override Layout.Size MeasureOverride(Layout.Size available)
    {
        int h = HasExplicitHeight ? AuthoredHeight : Tokens.ControlHeightSm;

        // Hosted content: a square at control height for icon-sized content, growing per axis to fit
        // larger content. The floor matches the icon-only toggle so a sun/moon Swap reads as a square.
        if (_content is not null)
        {
            var cs = _content.Measure(available);
            int cw = Math.Max(Tokens.ControlHeightSm, cs.Width + ContentSlack);
            int ch = Math.Max(Tokens.ControlHeightSm, cs.Height);
            return new Layout.Size(HasExplicitWidth ? AuthoredWidth : cw, HasExplicitHeight ? AuthoredHeight : ch);
        }

        bool hasText = !string.IsNullOrEmpty(Text);

        // Icon-only: a square at control height (matches the web size=icon toggle).
        if (Icon is not null && !hasText)
            return new Layout.Size(HasExplicitWidth ? AuthoredWidth : Tokens.ControlHeightSm, h);

        var (tw, _) = ThemeRenderer.MeasureText(Text, Tokens.FontSizeSm, fontWeight: Tokens.FontWeightBold);
        int w = Icon is null ? (int)tw + 24 : 8 + (int)IconSize + 6 + (int)tw + 12;
        return new Layout.Size(HasExplicitWidth ? AuthoredWidth : w, h);
    }

    public override void ArrangeOverride(Layout.Rectangle bounds)
    {
        // Pill button sized to its label on a solid/bordered background; cap so a stretching
        // parent can't spread it into a full-width bar with the label centred in empty space.
        var natural = Measure(new Layout.Size(bounds.Width, bounds.Height));
        base.ArrangeOverride(
            new Layout.Rectangle(
                bounds.X,
                bounds.Y,
                Math.Min(bounds.Width, natural.Width),
                Math.Min(bounds.Height, natural.Height)
            )
        );
    }

    protected override void OnDisposing()
    {
        _content?.Dispose();
        base.OnDisposing();
    }
}
