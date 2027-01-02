using System.Numerics;
using Darkraise.Graphics;
using Darkraise.Graphics.Rasterization;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Pdf.Rendering;

/// <summary>The coverage of small glyphs, which a page shows many times at the same place between two pixels.</summary>
internal sealed class GlyphCoverages
{
    private const int MaxBytes = 8 << 20;

    // What one counts for besides its values.
    private const int OwnBytes = 200;

    private readonly Dictionary<(GraphicsPath Outline, Vector2 Scale, float Across), PathCoverage?> _known = [];
    private int _bytes;

    /// <summary>Paints an upright glyph that stands on whole rows; false for one that is too large to keep.</summary>
    internal bool TryDraw(Canvas canvas, GraphicsPath outline, in Matrix3x2 matrix, SolidPaint paint)
    {
        const float Far = 1 << 20;
        if (!(Math.Abs(matrix.M31) < Far && Math.Abs(matrix.M32) < Far))
            return false;
        float left = MathF.Floor(matrix.M31);
        var key = (outline, new Vector2(matrix.M11, matrix.M22), matrix.M31 - left);
        if (!_known.TryGetValue(key, out PathCoverage? coverage))
        {
            coverage = canvas.GetCoverage(outline, new Matrix3x2D(matrix.M11, 0, 0, matrix.M22, key.Item3, 0));
            int bytes = OwnBytes + (coverage?.Bytes ?? 0);
            if (_bytes + bytes > MaxBytes)
            {
                _known.Clear();
                _bytes = 0;
            }

            _known[key] = coverage;
            _bytes += bytes;
        }

        if (coverage is null)
            return false;
        canvas.Cover(coverage, (int)left, (int)matrix.M32, paint);
        return true;
    }
}
