namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A <see cref="StatusBarItem"/>'s semantic fill (window-shell.md §StatusBar pattern, States: "Invalid /
/// attention"). Glyph and text always carry the meaning too; the fill is never the only signal.
/// </summary>
public enum StatusBarItemEmphasis
{
    None,
    Warning,
    Error,
}

/// <summary>
/// One status bar cell (window-shell.md §StatusBar pattern): an optional glyph and a Small label, full
/// bar height. An item with <see cref="Activated"/> set is interactive — hand cursor, hover and pressed
/// fills, a Tab stop activated by Enter/Space; one without is inert and never reacts to the pointer.
/// Colours follow the owning <see cref="StatusBar.Tone"/> and are resolved when the style is built, so a
/// bar that changes tone calls <see cref="OnBarToneChanged"/> on its items.
/// </summary>
public class StatusBarItem : Control
{
    private const int GlyphSize = 14;

    private string _text = "";
    private IconKind? _icon;
    private bool _prominent;
    private StatusBarItemEmphasis _emphasis;
    private Action? _activated;
    private string? _toolTip;
    private Tooltip? _tooltip;

    public StatusBarItem()
    {
        UsesBoxModel = true;
    }

    public string Text
    {
        get => _text;
        set
        {
            value ??= "";
            if (_text == value)
                return;
            _text = value;
            RequestHostLayout();
            Invalidate();
        }
    }

    public IconKind? Icon
    {
        get => _icon;
        set
        {
            if (_icon == value)
                return;
            _icon = value;
            RequestHostLayout();
            Invalidate();
        }
    }

    /// <summary>A stronger resting fill, for the segment the bar leads with.</summary>
    public bool Prominent
    {
        get => _prominent;
        set
        {
            if (_prominent == value)
                return;
            _prominent = value;
            InvalidateBoxStyle(animate: false);
            Invalidate();
        }
    }

    public StatusBarItemEmphasis Emphasis
    {
        get => _emphasis;
        set
        {
            if (_emphasis == value)
                return;
            _emphasis = value;
            InvalidateBoxStyle(animate: false);
            Invalidate();
        }
    }

    /// <summary>What a click, Enter or Space runs. Null makes the item inert.</summary>
    public Action? Activated
    {
        get => _activated;
        set
        {
            _activated = value;
            Cursor = value is null ? CursorType.Arrow : CursorType.Hand;
            Focusable = value is not null;
            InvalidateBoxStyle(animate: false);
        }
    }

    public bool IsInteractive => _activated is not null;

    /// <summary>Hover text; for an interactive item it names the action ("Change zoom").</summary>
    public string? ToolTip
    {
        get => _toolTip;
        set
        {
            _toolTip = value;
            if (string.IsNullOrEmpty(value) && _tooltip is not null)
                _tooltip.Target = null;
        }
    }

    protected override bool ActivatesOnEnter => IsInteractive;
    protected override bool ActivatesOnSpace => IsInteractive;

    internal void OnBarToneChanged()
    {
        InvalidateBoxStyle(animate: false);
        Invalidate();
    }

    private StatusBarTone BarTone()
    {
        for (Control? p = Parent; p is not null; p = p.Parent)
            if (p is StatusBar bar)
                return bar.Tone;
        return StatusBarTone.Neutral;
    }

    private ColorSet? EmphasisSet =>
        _emphasis switch
        {
            StatusBarItemEmphasis.Warning => Tokens.Warning,
            StatusBarItemEmphasis.Error => Tokens.Destructive,
            _ => null,
        };

    internal Color ForegroundColor()
    {
        if (EmphasisSet is { } set)
            return set.Foreground;
        if (BarTone() == StatusBarTone.Accent)
            return Tokens.Primary.Foreground;
        return (IsInteractive && IsHovered) || _prominent ? Tokens.Foreground : Tokens.ForegroundMuted;
    }

    protected override BoxStyle ComputeBoxStyle()
    {
        bool accent = BarTone() == StatusBarTone.Accent;
        bool hover = IsInteractive && IsHovered;
        bool pressed = IsInteractive && IsPressed;
        Color background;
        if (EmphasisSet is { } set)
            background =
                pressed ? set.Pressed
                : hover ? set.Hover
                : set.Base;
        else if (accent)
            // Overlays of the band's own text colour, so a light accent with dark text darkens rather than
            // washing out.
            background =
                pressed ? Tokens.Primary.Foreground.WithAlpha(61)
                : hover ? Tokens.Primary.Foreground.WithAlpha(36)
                : _prominent ? Tokens.Primary.Pressed
                : Color.Transparent;
        else
            background =
                pressed ? Tokens.PressStepFor(HostSurface)
                : hover ? Tokens.HoverStepFor(HostSurface)
                : _prominent ? Tokens.Surface2
                : Color.Transparent;

        FocusRing? ring = null;
        if (IsFocusVisible)
            // The default ring's accent halo would vanish on the accent band, so the band gets a flush
            // ring in its own text colour instead.
            ring = accent ? new FocusRing(Color.Transparent, 0f, 0f, Tokens.Primary.Foreground, 1f) : FocusRing.Default(Tokens);

        return new BoxStyle
        {
            Background = background,
            // Qualified: inside a Control, the bare name CornerRadius is the inherited int? property.
            Radius = accent ? Graphics.CornerRadius.Zero : new Graphics.CornerRadius(Tokens.RadiusSm),
            FocusRing = ring,
            ClipChildren = false,
        };
    }

    public override Size MeasureOverride(Size available)
    {
        float width = Tokens.SpacingSm * 2;
        if (_icon is not null)
            width += GlyphSize + (_text.Length > 0 ? Tokens.SpacingXs : 0);
        if (_text.Length > 0)
            width += ThemeRenderer.MeasureText(_text, Tokens.FontSizeSm).Width;
        int height = available.Height > 0 && available.Height < int.MaxValue / 2 ? available.Height : Tokens.CellSm;
        return new Size(
            HasExplicitWidth ? AuthoredWidth : (int)MathF.Ceiling(width),
            HasExplicitHeight ? AuthoredHeight : height
        );
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        var fg = ForegroundColor();
        float x = contentArea.X + Tokens.SpacingSm;
        if (_icon is { } icon)
        {
            IconPainter.Stroke(ctx, icon, x, contentArea.Y + (contentArea.Height - GlyphSize) / 2f, GlyphSize, fg);
            x += GlyphSize + Tokens.SpacingXs;
        }
        if (_text.Length > 0)
            ThemeRenderer.DrawText(
                ctx,
                _text,
                fg,
                x,
                contentArea.Y,
                contentArea.X + contentArea.Width - x,
                contentArea.Height,
                fontSize: Tokens.FontSizeSm,
                vAlign: 1
            );
    }

    protected internal override void OnMouseEnter()
    {
        // Attached before base raises MouseEntered: the tooltip starts its dwell from that event, so an
        // attachment made after it would miss the first hover.
        if (!string.IsNullOrEmpty(_toolTip))
        {
            _tooltip ??= new Tooltip();
            _tooltip.Text = _toolTip;
            if (!ReferenceEquals(_tooltip.Target, this))
                _tooltip.Target = this;
        }
        base.OnMouseEnter();
    }

    protected internal override void OnClick()
    {
        base.OnClick();
        _activated?.Invoke();
    }

    protected override void OnDisposing()
    {
        if (_tooltip is not null)
        {
            _tooltip.Target = null;
            _tooltip.Dispose();
        }
        base.OnDisposing();
    }
}
