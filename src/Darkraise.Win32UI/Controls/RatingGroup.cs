namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Star-rating selector — mirrors the web template's <c>&lt;RatingGroup&gt;</c>.
/// Renders <see cref="Max"/> star glyphs in a horizontal row. Clicking
/// the <i>n</i>-th star sets <see cref="Value"/> to <i>n</i>; hovering
/// previews the value. Read-only when <see cref="IsReadOnly"/> is true.
/// </summary>
public class RatingGroup : Control
{
    public RatingGroup()
    {
        UsesBoxModel = true;
        Cursor = CursorType.Hand;
    }

    public int Max { get; set; } = 5;
    public int Value { get; set; }
    public bool IsReadOnly { get; set; }
    public event System.Action<int>? ValueChanged;

    private int _hoverValue = -1;

    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        const int starSize = 20;
        const int gap = 4;
        int activeUpTo = _hoverValue > 0 ? _hoverValue : Value;
        for (int i = 0; i < Max; i++)
        {
            int sx = contentArea.X + i * (starSize + gap);
            int sy = contentArea.Y + (contentArea.Height - starSize) / 2;
            // Approximate a star with a centred circle — fine for a first cut;
            // replace with a path-built 5-point star later. Active stars are a
            // solid accent fill; empty stars are a muted outline ring so they
            // stay visible on any surface (a near-background fill would vanish).
            if (i < activeUpTo)
                ctx.FillEllipse(sx, sy, starSize, starSize, Tokens.Warning.Base);
            else
                ctx.DrawEllipse(sx, sy, starSize, starSize, Tokens.ForegroundMuted, 1.5f);
        }
    }

    public override Layout.Size MeasureOverride(Layout.Size available)
    {
        int w = Max * 20 + (Max - 1) * 4;
        return new Layout.Size(HasExplicitWidth ? Width : w, HasExplicitHeight ? Height : 24);
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        if (IsReadOnly)
            return;
        const int starSize = 20;
        const int gap = 4;
        int idx = x / (starSize + gap);
        var newHover = System.Math.Clamp(idx + 1, 0, Max);
        if (newHover != _hoverValue)
        {
            _hoverValue = newHover;
            Invalidate();
        }
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        if (_hoverValue != -1)
        {
            _hoverValue = -1;
            Invalidate();
        }
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (IsReadOnly || button != MouseButton.Left)
            return;
        const int starSize = 20;
        const int gap = 4;
        int idx = x / (starSize + gap);
        var newValue = System.Math.Clamp(idx + 1, 0, Max);
        if (newValue != Value)
        {
            Value = newValue;
            ValueChanged?.Invoke(newValue);
            Invalidate();
        }
    }
}
