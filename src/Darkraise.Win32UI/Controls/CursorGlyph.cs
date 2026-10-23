namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// One glyph of a <see cref="CustomCursor.FromGlyph"/> cursor: a Lucide <see cref="IconKind"/> or a
/// <see cref="CustomIconPainter"/>, drawn by the same painters the icon slots use.
/// </summary>
public readonly record struct CursorGlyph
{
    private CursorGlyph(IconKind kind, CustomIconPainter? painter)
    {
        Kind = kind;
        Painter = painter;
    }

    public IconKind Kind { get; }

    public CustomIconPainter? Painter { get; }

    public static CursorGlyph Icon(IconKind kind) => new(kind, null);

    public static CursorGlyph Painted(CustomIconPainter painter)
    {
        ArgumentNullException.ThrowIfNull(painter);
        return new(IconKind.None, painter);
    }

    internal void Draw(IDrawingContext ctx, float x, float y, float size, Color color)
    {
        if (Painter is { } painter)
            painter(ctx, x, y, size, color);
        else
            IconPainter.Stroke(ctx, Kind, x, y, size, color);
    }
}
