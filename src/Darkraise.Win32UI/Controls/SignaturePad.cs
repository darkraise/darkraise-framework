namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Mouse-drawn signature capture — mirrors the web template's
/// <c>&lt;SignaturePad&gt;</c>. Captures mouse drags as poly-lines;
/// Clear() resets the canvas.
/// </summary>
public class SignaturePad : Control
{
    public SignaturePad()
    {
        UsesBoxModel = true;
        Focusable = true;
        Cursor = CursorType.IBeam;
    }

    private readonly System.Collections.Generic.List<System.Collections.Generic.List<(int X, int Y)>> _strokes = [];
    private System.Collections.Generic.List<(int X, int Y)>? _current;

    public void Clear()
    {
        _strokes.Clear();
        Invalidate();
    }

    protected override BoxStyle ComputeBoxStyle() =>
        new()
        {
            Background = new Color(255, 255, 255),
            BorderColor = Tokens.Border,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusMd),
        };

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        var color = Tokens.Foreground;
        foreach (var stroke in _strokes)
        {
            if (stroke.Count < 2)
                continue;
            for (int i = 1; i < stroke.Count; i++)
            {
                ctx.DrawLine(stroke[i - 1].X, stroke[i - 1].Y, stroke[i].X, stroke[i].Y, color, 2f);
            }
        }
        if (_current is { Count: > 1 } cur)
        {
            for (int i = 1; i < cur.Count; i++)
                ctx.DrawLine(cur[i - 1].X, cur[i - 1].Y, cur[i].X, cur[i].Y, color, 2f);
        }
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button != MouseButton.Left)
            return;
        _current = [(x, y)];
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        if (_current is null || !IsPressed)
            return;
        _current.Add((x, y));
        Invalidate();
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (_current is { Count: > 1 })
            _strokes.Add(_current);
        _current = null;
    }
}
