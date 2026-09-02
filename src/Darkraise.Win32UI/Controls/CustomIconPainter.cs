namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// Paints a control's icon slot with something other than a Lucide <see cref="IconKind"/> — a
/// bitmap atlas cell, a consumer's own glyph set. The control passes the slot it would have
/// stroked the Lucide icon into and the foreground it would have used, so the two kinds of icon
/// are interchangeable in layout and colour.
/// </summary>
public delegate void CustomIconPainter(IDrawingContext ctx, float x, float y, float size, Color foreground);
