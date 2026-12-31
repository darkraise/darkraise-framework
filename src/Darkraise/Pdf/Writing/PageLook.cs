using Darkraise.Graphics;

namespace Darkraise.Pdf.Writing;

/// <summary>How far drawing covers what lies under it, and how it mixes with it.</summary>
internal readonly record struct PageLook(double FillAlpha, double StrokeAlpha, PaintBlend Blend)
{
    internal static readonly PageLook Start = new(1, 1, PaintBlend.Normal);
}
