using System.Collections.Immutable;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Rendering;

namespace Darkraise.Imaging.Text;

/// <summary>Lays text out for the engine, set on <see cref="EngineOptions.Text"/>. Must be safe to call from
/// any thread; each layout it returns is used from one thread at a time.</summary>
public interface ITextBackend
{
    /// <summary>Lays <paramref name="content"/> out at <paramref name="ppi"/> pixels per inch; the caller disposes
    /// the layout.</summary>
    ITextLayout CreateLayout(TextContent content, double ppi);
}

/// <summary>One laid-out <see cref="TextContent"/>. Metrics and hit-testing are in layout space: the origin is
/// the content's draw origin, before its <c>Anchor</c> and <c>Transform</c>.</summary>
public interface ITextLayout : IDisposable
{
    /// <summary>The bounds of the laid-out text.</summary>
    RectD Metrics { get; }

    /// <summary>Every grapheme-cluster boundary as a UTF-16 offset, from 0 to the text's length.</summary>
    ImmutableArray<int> ClusterBoundaries();

    /// <summary>The caret index nearest the layout-space point.</summary>
    int HitTestPoint(float x, float y);

    /// <summary>The caret rectangle at the UTF-16 offset <paramref name="position"/>.</summary>
    TextCaretMetrics HitTestTextPosition(int position);

    /// <summary>The rectangles covering <paramref name="length"/> UTF-16 units from <paramref name="start"/>, one per
    /// visual run.</summary>
    ImmutableArray<RectD> HitTestTextRange(int start, int length);

    /// <summary>Same contract as <see cref="IParametricContent.Rasterize"/>, in document space.</summary>
    void Rasterize(in ContentRasterRequest request);

    /// <summary>Same contract as <see cref="IBufferParametricContent.RasterizeToBuffer"/>.</summary>
    void RasterizeToBuffer(RectI region, double scale, Span<byte> dest, TileFormat format, CancellationToken ct);
}

/// <summary>A caret's layout-space position and height.</summary>
public readonly record struct TextCaretMetrics(float X, float Y, float Height);
