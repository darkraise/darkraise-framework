namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A single nav row inside a <see cref="Sidebar"/> — icon on the left, label
/// on the right, with hover and active highlighting. Active state paints a
/// 3-pixel primary inset-left rail and switches the icon and label to the
/// primary accent, mirroring the web template's
/// <c>box-shadow: inset 3px 0 0 hsl(var(--primary))</c> sidebar item rule.
/// </summary>
public class SidebarItem : Panel
{
    private readonly Icon _icon;
    private readonly Label _label;
    private bool _isActive;
    private bool _isCollapsed;

    public SidebarItem(IconKind icon, string label)
    {
        Cursor = CursorType.Hand;
        Focusable = true;
        Padding = new Padding(12, 6);
        CornerRadius = 6;
        Layout = new StackLayout(Orientation.Horizontal, 10) { Align = StackAlign.Center };

        // Children are hit-test transparent so hover/click target the row, not
        // the inner icon/label — matches the web template's sidebar nav rule
        // where the entire row is the focusable element.
        _icon = new Icon
        {
            Kind = icon,
            IconSize = 16,
            Color = ThemeColor.Muted,
            IsHitTestVisible = false,
        };
        _label = new Label
        {
            Text = label,
            FontSizeKind = FontSize.Sm,
            IsHitTestVisible = false,
        };
        Add(_icon);
        Add(_label);
    }

    /// <summary>Icon glyph displayed on the left of the row.</summary>
    public IconKind IconKind
    {
        get => _icon.Kind;
        set => _icon.Kind = value;
    }

    /// <summary>Label text displayed next to the icon (hidden when collapsed).</summary>
    public string Label
    {
        get => _label.Text;
        set => _label.Text = value;
    }

    /// <summary>Whether the row represents the currently-selected page.</summary>
    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (_isActive == value)
                return;
            _isActive = value;
            _icon.Color = value ? ThemeColor.Primary : ThemeColor.Muted;
            _label.TextColor = value ? ThemeColor.Primary : ThemeColor.Default;
            _label.FontWeight = value ? 600 : 400;
            InvalidateBoxStyle();
        }
    }

    /// <summary>
    /// Set by the owning <see cref="Sidebar"/> when the sidebar's collapsed
    /// state changes. Hides the label so only the icon remains visible.
    /// </summary>
    internal bool IsCollapsed
    {
        get => _isCollapsed;
        set
        {
            if (_isCollapsed == value)
                return;
            _isCollapsed = value;
            _label.Visible = !value;
            PerformLayout();
        }
    }

    protected override BoxStyle ComputeBoxStyle()
    {
        var bg = IsActive || IsHovered ? Tokens.Surface2 : Color.Transparent;
        return new BoxStyle
        {
            Background = bg,
            Radius = new CornerRadius(Tokens.RadiusMd),
            ClipChildren = true,
        };
    }

    /// <summary>
    /// Active-state accent border: a 1-pixel primary stroke around the entire
    /// row plus a 3-pixel primary rail bulging out of the left edge. The
    /// thick left rail keeps the inset-shadow "currently selected" affordance
    /// the web template renders via
    /// <c>box-shadow: inset 3px 0 0 hsl(var(--primary))</c>, while the
    /// perimeter stroke makes the active state read clearly on busy
    /// backgrounds. Everything is clipped to the row's rounded shape so the
    /// corners follow the row's <see cref="ThemeTokens.RadiusMd"/> curve.
    /// </summary>
    protected internal override void OnPaintForeground(IDrawingContext ctx, Layout.Rectangle area)
    {
        if (!IsActive)
            return;
        var primary = Tokens.Primary.Base;
        var radius = new CornerRadius(Tokens.RadiusMd);

        // 1-pixel primary perimeter — drawn first so the 3-px left rail
        // overpaints the left segment for a clean inset look.
        ctx.DrawRoundedRect(0.5f, 0.5f, Width - 1f, Height - 1f, radius, primary, 1f);

        // 3-pixel primary rail along the left edge. Clipped to the rounded
        // shape so the rail's top and bottom follow the corner curve rather
        // than poking out as a sharp rectangle.
        ctx.SetClipRoundedRect(0, 0, Width, Height, radius);
        ctx.FillRectangle(0, 0, 3, Height, primary);
        ctx.ResetClip();
    }

    public override Size MeasureOverride(Size available) =>
        new(HasExplicitWidth ? Width : available.Width, HasExplicitHeight ? Height : Tokens.ControlHeight);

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
}
