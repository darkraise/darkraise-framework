namespace Darkraise.Win32UI.Dialogs;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A clickable left-aligned nav row in the file-browser nav pane — a leading icon + label, with
/// an optional drive capacity bar beneath. Mirrors <see cref="SidebarItem"/>: hand cursor, hover
/// fill via <see cref="ComputeBoxStyle"/>, and the inherited <see cref="Control.Click"/> event.
/// </summary>
internal sealed class NavItem : Control
{
    private readonly IconKind _icon;
    private string _label;
    private double? _usedFraction; // null = no capacity bar (Quick-access shortcut)

    public NavItem(IconKind icon, string label, double? usedFraction = null)
    {
        _icon = icon;
        _label = label;
        _usedFraction = usedFraction;
        UsesBoxModel = true;
        Cursor = CursorType.Hand;
        Focusable = true;
    }

    public string Label => _label;

    /// <summary>Replaces the label and capacity bar; a bar changes the row's height.</summary>
    public void Update(string label, double? usedFraction)
    {
        _label = label;
        _usedFraction = usedFraction;
        RequestHostLayout();
        Invalidate();
    }

    private bool _isSelected;

    /// <summary>Whether this shortcut is the current directory or its nearest ancestor (active row).</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value)
                return;
            _isSelected = value;
            InvalidateBoxStyle();
        }
    }

    protected override BoxStyle ComputeBoxStyle() =>
        new()
        {
            Background = IsSelected || IsHovered ? Tokens.Surface2 : Color.Transparent,
            // Active row: a 1px primary rounded border via the box pipeline (matches SidebarItem); a
            // hand-stroked outline over the fill would stack two AA edges and read as ~2px.
            BorderColor = IsSelected ? Tokens.Primary.Base : (Color?)null,
            BorderWidth = IsSelected ? 1f : 0f,
            Radius = new CornerRadius(Tokens.RadiusMd),
            ClipChildren = false,
            FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null,
        };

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

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle area)
    {
        var t = Tokens;
        const float iconSize = 16f;
        const float pad = 8f;
        float x = area.X + pad;
        bool hasBar = _usedFraction is not null;

        // Icon + label: vertically centred when there's no bar, pinned to the top third when there is.
        float rowH = hasBar ? 18f : area.Height;
        float rowY = hasBar ? area.Y + 4 : area.Y;
        float iconY = rowY + (rowH - iconSize) / 2f;
        IconPainter.Stroke(ctx, _icon, x, iconY, iconSize, t.Primary.Base, 1.35f);

        float textX = x + iconSize + 8;
        var labelColor = IsSelected ? t.Primary.Base : t.Foreground;
        int labelStyle = IsSelected ? 1 : 0; // bold the active row's label, like SidebarItem
        ctx.DrawText(
            _label,
            t.FontFamily,
            t.FontSizeSm,
            labelStyle,
            labelColor,
            textX,
            rowY,
            area.Right - pad - textX,
            rowH,
            0,
            1
        );

        if (_usedFraction is { } used)
        {
            const float barH = 4f;
            float barY = area.Bottom - barH - 6;
            float barX = textX;
            float barW = area.Right - pad - barX;
            if (barW > barH)
            {
                ctx.FillRoundedRect(barX, barY, barW, barH, barH / 2f, t.Surface3);
                float fillW = (float)(barW * Math.Clamp(used, 0, 1));
                if (fillW > 1)
                    ctx.FillRoundedRect(barX, barY, Math.Max(fillW, barH), barH, barH / 2f, t.Primary.Base);
            }
        }
    }

    public override Size MeasureOverride(Size available) => new(available.Width, _usedFraction is null ? 30 : 40);
}
