using System.Collections.Immutable;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Rendering;

namespace Darkraise.Imaging.Text;

/// <summary>Lays text out for the engine, set on <see cref="EngineOptions.Text"/>. Must be safe to call from
/// any thread; each layout it returns is used from one thread at a time.</summary>
public interface ITextBackend
{
    ITextLayout CreateLayout(TextContent content, double ppi);
}

/// <summary>One laid-out <see cref="TextContent"/>. Metrics and hit-testing are in layout space: the origin is
/// the content's draw origin, before its <c>Anchor</c> and <c>Transform</c>.</summary>
public interface ITextLayout : IDisposable
{
    RectD Metrics { get; }

    /// <summary>Every grapheme-cluster boundary as a UTF-16 offset, from 0 to the text's length.</summary>
    ImmutableArray<int> ClusterBoundaries();

    /// <summary>The caret index nearest the layout-space point.</summary>
    int HitTestPoint(float x, float y);

    TextCaretMetrics HitTestTextPosition(int position);

    ImmutableArray<RectD> HitTestTextRange(int start, int length);

    /// <summary>Same contract as <see cref="IParametricContent.Rasterize"/>, in document space.</summary>
    void Rasterize(in ContentRasterRequest request);

    /// <summary>Same contract as <see cref="IBufferParametricContent.RasterizeToBuffer"/>.</summary>
    void RasterizeToBuffer(RectI region, double scale, Span<byte> dest, TileFormat format, CancellationToken ct);
}

public readonly record struct TextCaretMetrics(float X, float Y, float Height);
