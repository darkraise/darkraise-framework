using Darkraise.Imaging.Primitives;
using Darkraise.Text.Fonts;

namespace Darkraise.Graphics.Text;

// A font's hinted outlines in pixels, y pointing down, kept for the next time at each size.
internal sealed class HintedOutlineCache(FontInstance font)
{
    private const int MaxKeptSizes = 16;
    private const int MaxKeptPoints = 1 << 20;

    // Fonts are hinted for sizes in 64ths of a pixel.
    private const double Steps = 64;

    private readonly Dictionary<int, (HintedFont? Font, Dictionary<ushort, GraphicsPath> Paths)> _sizes = [];
    private int _keptPoints;

    // Null when the glyphs are not hinted at this size, which is in pixels.
    internal GraphicsPath? Get(ushort glyphId, double size, CancellationToken cancellationToken)
    {
        if (!(size is >= HintedFont.MinSize and <= HintedFont.MaxSize))
            return null;
        int key = (int)Math.Round(size * Steps);
        if (!_sizes.TryGetValue(key, out (HintedFont? Font, Dictionary<ushort, GraphicsPath> Paths) kept))
        {
            if (_sizes.Count == MaxKeptSizes)
                Clear();
            kept = (font.Hint(key / Steps, cancellationToken), []);
            _sizes.Add(key, kept);
        }

        if (kept.Font is null)
            return null;
        if (kept.Paths.TryGetValue(glyphId, out GraphicsPath? path))
            return path;
        var sink = new OutlinePathSink();
        kept.Font.GetOutline(glyphId, sink, cancellationToken);
        path = sink.ToPath().Transform(Matrix3x2D.Scale(1, -1));
        if (_keptPoints + path.Points.Length > MaxKeptPoints)
        {
            Clear();
            _sizes.Add(key, kept with { Paths = [] });
            kept = _sizes[key];
        }

        _keptPoints += path.Points.Length;
        kept.Paths.Add(glyphId, path);
        return path;
    }

    private void Clear()
    {
        _sizes.Clear();
        _keptPoints = 0;
    }
}
