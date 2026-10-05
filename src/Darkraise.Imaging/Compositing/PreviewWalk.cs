using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Compositing;

/// <summary>
/// What one directly rendered preview tile needs at its leaves: the pyramid level it draws at, and the
/// preview that says what moves. Coordinates the walk hands around are canvas pixels AT THAT LEVEL, which is
/// why the stock level-0 reads cannot serve a level above 0.
/// </summary>
internal sealed class PreviewWalk
{
    internal PreviewWalk(TransformPreview preview, int level)
    {
        Preview = preview;
        Level = level;
        Step = 1 << level;
        Scale = 1.0 / Step;
    }

    internal TransformPreview Preview { get; }

    internal int Level { get; }

    /// <summary>Document pixels per level pixel.</summary>
    internal int Step { get; }

    /// <summary>Level pixels per document pixel.</summary>
    internal double Scale { get; }

    internal LevelTileCache Cache => Preview.Cache;

    internal bool IsMapped(LayerId id) => Preview.MappedIds.Contains(id);

    internal bool IsFloatSource(LayerId id) => Preview.Float is { } f && f.SourceLayer == id;

    /// <summary>A raster layer the stock level-0 run cannot draw here.</summary>
    internal bool TakesRaster(RasterLayer layer) =>
        Level > 0 || IsMapped(layer.Id) || IsFloatSource(layer.Id);

    /// <summary>Null when the stock level-0 mask read is exact, which keeps that path byte-identical.</summary>
    internal MaskCoverageView? MaskView(LayerNode owner, LayerMask mask)
    {
        // A linked mask moves with its layer, exactly as the commit's linked-mask rule resamples it through
        // the same map; an unlinked one stays where it is.
        bool mapped = mask.LinkedToLayer && IsMapped(owner.Id);
        return Level == 0 && !mapped ? null : new LevelMaskView(this, mask, mapped);
    }

    internal PointD DocumentCentre(int x, int y) => new((x + 0.5) * Step, (y + 0.5) * Step);
}

internal sealed class LevelMaskView(PreviewWalk walk, LayerMask mask, bool mapped)
    : MaskCoverageView
{
    private readonly LevelReader _reader = new(walk.Cache, LevelSource.Mask(mask), walk.Level);

    internal override byte Coverage8(int x, int y)
    {
        var at = walk.DocumentCentre(x, y);
        if (mapped && !walk.Preview.Map.TryInverse(at, out at))
            return mask.DefaultValue;
        return _reader.SampleCoverage(
            (at.X - mask.Offset.X) * walk.Scale,
            (at.Y - mask.Offset.Y) * walk.Scale
        );
    }

    public override void Dispose() => _reader.Dispose();
}

/// <summary>
/// One raster layer as a preview reads it: at the walk's level, through its offset. A pixel whose read is
/// outside the layer, in a zero-uniform tile, or blended to nothing contributes nothing, which is exactly
/// what the stock level-0 run skips.
/// </summary>
internal sealed class PreviewRasterSampler : IDisposable
{
    private readonly PreviewWalk _walk;
    private readonly RasterLayer _layer;
    private readonly LevelReader _reader;
    private readonly bool _mapped;
    private readonly FloatingPixels? _float;
    private readonly LevelReader? _cutReader;
    private readonly LevelReader? _floatReader;

    internal PreviewRasterSampler(PreviewWalk walk, RasterLayer layer)
    {
        _walk = walk;
        _layer = layer;
        _reader = new LevelReader(walk.Cache, LevelSource.Color(layer.Surface), walk.Level);
        _mapped = walk.IsMapped(layer.Id);
        if (walk.IsFloatSource(layer.Id))
        {
            var f = walk.Preview.Float!;
            _float = f;
            _cutReader = new LevelReader(walk.Cache, LevelSource.Color(f.Cut!), walk.Level);
            _floatReader = new LevelReader(walk.Cache, LevelSource.Color(f.Pixels), walk.Level);
        }
    }

    internal bool Sample(int x, int y, out float r, out float g, out float b, out float a)
    {
        if (_float is { } f)
            return SampleFloat(f, x, y, out r, out g, out b, out a);
        var at = _walk.DocumentCentre(x, y);
        if (_mapped && !_walk.Preview.Map.TryInverse(at, out at))
        {
            r = g = b = a = 0f;
            return false;
        }
        return _reader.Sample(
                (at.X - _layer.Offset.X) * _walk.Scale,
                (at.Y - _layer.Offset.Y) * _walk.Scale,
                out r,
                out g,
                out b,
                out a
            ) == SampleKind.Value;
    }

    // The layer inside the lifted bounds reads the cut (its pixels with the lift taken out) and its own
    // pixels elsewhere; the float lands over that through the map, as the commit merges it into the layer.
    private bool SampleFloat(
        FloatingPixels f,
        int x,
        int y,
        out float r,
        out float g,
        out float b,
        out float a
    )
    {
        var at = _walk.DocumentCentre(x, y);
        // The commit writes into the layer's own surface and never grows it, so float pixels landing past
        // its edge are dropped; the cut there is empty already.
        double lx = at.X - _layer.Offset.X,
            ly = at.Y - _layer.Offset.Y;
        var size = _layer.Surface.Size;
        if (lx < 0 || ly < 0 || lx >= size.Width || ly >= size.Height)
        {
            r = g = b = a = 0f;
            return false;
        }
        var cut = f.Bounds;
        bool inCut = at.X >= cut.X && at.X < cut.Right && at.Y >= cut.Y && at.Y < cut.Bottom;
        float br,
            bg,
            bb,
            ba;
        var baseKind = inCut
            ? _cutReader!.Sample(
                (at.X - cut.X) * _walk.Scale,
                (at.Y - cut.Y) * _walk.Scale,
                out br,
                out bg,
                out bb,
                out ba
            )
            : _reader.Sample(
                (at.X - _layer.Offset.X) * _walk.Scale,
                (at.Y - _layer.Offset.Y) * _walk.Scale,
                out br,
                out bg,
                out bb,
                out ba
            );
        if (baseKind != SampleKind.Value)
            br = bg = bb = ba = 0f;

        float fr = 0f,
            fg = 0f,
            fb = 0f,
            fa = 0f;
        if (
            _walk.Preview.Map.TryInverse(at, out var src)
            && _floatReader!.Sample(
                (src.X - f.Origin.X) * _walk.Scale,
                (src.Y - f.Origin.Y) * _walk.Scale,
                out fr,
                out fg,
                out fb,
                out fa
            ) != SampleKind.Value
        )
            fa = 0f;

        a = fa + (ba * (1f - fa));
        if (a <= 0f)
        {
            r = g = b = 0f;
            return false;
        }
        float under = ba * (1f - fa);
        r = ((fr * fa) + (br * under)) / a;
        g = ((fg * fa) + (bg * under)) / a;
        b = ((fb * fa) + (bb * under)) / a;
        return true;
    }

    public void Dispose()
    {
        _reader.Dispose();
        _cutReader?.Dispose();
        _floatReader?.Dispose();
    }
}
