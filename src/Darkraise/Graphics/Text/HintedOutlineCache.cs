using Darkraise.Imaging;
using Darkraise.Imaging.Primitives;
using Darkraise.Text.Fonts;

namespace Darkraise.Graphics.Text;

// A font's hinted outlines in pixels, y pointing down, kept for the next time at each size.
internal sealed class HintedOutlineCache(FontInstance font)
{
    private const int MaxKeptSizes = 8;

    // How much narrower or wider than asked for a font that knows whole sizes alone may be hinted.
    private const double MaxSizeError = 1.0 / 16;
    private const int MaxKeptPoints = 1 << 20;

    // Fonts are hinted for sizes in 64ths of a pixel.
    private const double Steps = 64;

    private readonly Dictionary<int, (HintedFont? Font, Dictionary<ushort, GraphicsPath?> Paths)> _sizes = [];
    private int _keptPoints;

    // Null when the glyph is not hinted at this size, which is in pixels, or its program fails.
    internal GraphicsPath? Get(ushort glyphId, double size, CancellationToken cancellationToken)
    {
        if (!(size is >= HintedFont.MinSize and <= HintedFont.MaxSize))
            return null;
        int key = (int)Math.Round(size * Steps);
        if (!_sizes.TryGetValue(key, out (HintedFont? Font, Dictionary<ushort, GraphicsPath?> Paths) kept))
        {
            if (_sizes.Count == MaxKeptSizes)
                Clear();
            kept = (Hint(size, key / Steps, cancellationToken), []);
            _sizes.Add(key, kept);
        }

        if (kept.Font is null)
            return null;
        if (kept.Paths.TryGetValue(glyphId, out GraphicsPath? path))
            return path;
        path = Read(kept.Font, glyphId, size, cancellationToken);
        int points = path?.Points.Length ?? 0;
        if (_keptPoints + points > MaxKeptPoints)
        {
            Clear();
            _sizes.Add(key, kept with { Paths = [] });
            kept = _sizes[key];
        }

        _keptPoints += points;
        kept.Paths.Add(glyphId, path);
        return path;
    }

    private HintedFont? Hint(double size, double key, CancellationToken cancellationToken)
    {
        try
        {
            HintedFont? hinted = font.Hint(key, cancellationToken);
            return hinted is not null && Math.Abs(hinted.Size - size) <= MaxSizeError * size ? hinted : null;
        }
        catch (FileFormatException)
        {
            return null;
        }
    }

    // As wide as asked for, so that the glyphs fit their advances.
    private static GraphicsPath? Read(HintedFont hinted, ushort glyphId, double size, CancellationToken cancellationToken)
    {
        var sink = new OutlinePathSink();
        try
        {
            hinted.GetOutline(glyphId, sink, cancellationToken);
        }
        catch (FileFormatException)
        {
            return null;
        }

        return sink.ToPath().Transform(Matrix3x2D.Scale(size / hinted.Size, -1));
    }

    private void Clear()
    {
        _sizes.Clear();
        _keptPoints = 0;
    }
}
