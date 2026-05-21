namespace Darkraise.Win32UIDemo;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Sidebar navigation row used by <c>ShellView</c>. Renders a real
/// <see cref="Icon"/> + label pair with hover and active highlighting.
/// Mirrors the web template's <c>SidebarNav</c> item.
/// </summary>
public class NavRow : Panel
{
    public NavRow(IconKind icon, string label)
    {
        Cursor = CursorType.Hand;
        Focusable = true;
        Padding = new Padding(12, 6);
        CornerRadius = 6;
        Layout = new StackLayout(Orientation.Horizontal, 10) { Align = StackAlign.Center };

        // Children are hit-test transparent so hover doesn't flicker as the
        // mouse moves between the row background and the icon/label.
        _icon = new Icon { Kind = icon, IconSize = 16, Color = ThemeColor.Muted, IsHitTestVisible = false };
        _label = new Label { Text = label, FontSizeKind = FontSize.Sm, IsHitTestVisible = false };
        Add(_icon);
        Add(_label);
    }

    private readonly Icon _icon;
    private readonly Label _label;
    private bool _isActive;

    public bool IsActive
    {
        get => _isActive;
        set
        {
            _isActive = value;
            _icon.Color = value ? ThemeColor.Primary : ThemeColor.Muted;
            _label.TextColor = value ? ThemeColor.Primary : ThemeColor.Default;
            _label.FontWeight = value ? 600 : 400;
            InvalidateBoxStyle();
        }
    }

    protected override BoxStyle ComputeBoxStyle()
    {
        var bg = IsActive
            ? new Color(Tokens.Primary.Base.R, Tokens.Primary.Base.G, Tokens.Primary.Base.B, 40)
            : (IsHovered ? Tokens.Surface2 : Color.Transparent);
        return new BoxStyle
        {
            Background = bg,
            Radius = new CornerRadius(Tokens.RadiusMd),
            ClipChildren = true,
        };
    }

    public override Size MeasureOverride(Size available)
        => new(HasExplicitWidth ? Width : available.Width, HasExplicitHeight ? Height : 32);

    // protected (not protected internal) — InternalsVisibleTo doesn't cover the demo
    // assembly, so the inherited member is visible here only as protected.
    protected override void OnMouseEnter() { base.OnMouseEnter(); InvalidateBoxStyle(); }

    protected override void OnMouseLeave() { base.OnMouseLeave(); InvalidateBoxStyle(); }
}
