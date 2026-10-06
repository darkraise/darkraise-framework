using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;

namespace Darkraise.Imaging.Editor.Canvas;

/// <summary>One selection polyline transformed into physical screen pixels, ready for IPathBuilder.</summary>
public readonly record struct AntsPolyline(ImmutableArray<Vector2> Points, bool IsClosed);

/// <summary>
/// Device-free half of the marching-ants overlay (doc 12 §Document canvas, FR-UI-01/NFR-04). It caches
/// the document-to-screen transform — the expensive, pure part — keyed on the selection version and the
/// view transform, and advances the dash phase on the FX-06 frame tick. It deliberately holds no
/// IPathBuilder: that type is only obtainable from IDrawingContext.CreatePath, is device-backed,
/// and does not survive device loss, so the D1 painter builds one per paint under `using`.
/// The 100k vertex budget is not re-implemented here; SelectionOutlineExtractor already enforces it
/// (Selections/SelectionOutlineExtractor.cs:20) and reports the outcome through IsTruncated.
/// </summary>
public sealed class AntsModel
{
    public const float DashLength = 4f;
    public const float GapLength = 4f;

    /// <summary>Dash travel per millisecond, in screen pixels. Eight-pixel pattern wraps every ~267 ms.</summary>
    public const float AdvancePixelsPerMs = 0.03f;

    private ulong _cachedVersion;
    private bool _hasCachedOutline;
    private double _cachedScale;
    private PointD _cachedOrigin;

    [SuppressMessage(
        "Performance",
        "CA1822:Mark members as static",
        Justification = "Part of the AntsModel instance API (callers write model.PatternLength "
            + "alongside model.DashOffset); it does not need to be discoverable as a type-level constant."
    )]
    public float PatternLength => DashLength + GapLength;
    public float DashOffset { get; private set; }
    public int BuildCount { get; private set; }
    public ImmutableArray<AntsPolyline> Screen { get; private set; } = [];
    public bool HasGeometry => !Screen.IsDefaultOrEmpty;
    public bool IsSimplified { get; private set; }
    public int VertexCount { get; private set; }

    /// <summary>Returns true when the cache was rebuilt, so the caller knows a repaint is warranted.</summary>
    public bool Sync(SelectionOutline? outline, CanvasViewState view)
    {
        if (outline is null)
        {
            if (!_hasCachedOutline)
                return false;
            _hasCachedOutline = false;
            Screen = [];
            VertexCount = 0;
            IsSimplified = false;
            DashOffset = 0f; // a new selection restarts the animation from phase zero
            return true;
        }

        var viewUnchanged = view.Scale == _cachedScale && view.DocumentOrigin == _cachedOrigin;
        if (_hasCachedOutline && outline.SelectionVersion == _cachedVersion && viewUnchanged)
            return false;

        Build(outline, view);
        _hasCachedOutline = true;
        _cachedVersion = outline.SelectionVersion;
        _cachedScale = view.Scale;
        _cachedOrigin = view.DocumentOrigin;
        return true;
    }

    public void OnTick(float deltaMs) =>
        DashOffset = (DashOffset + deltaMs * AdvancePixelsPerMs) % PatternLength;

    private void Build(SelectionOutline outline, CanvasViewState view)
    {
        var lines = ImmutableArray.CreateBuilder<AntsPolyline>(outline.Polylines.Length);
        var vertices = 0;
        foreach (var polyline in outline.Polylines)
        {
            var source = polyline.Points.Span;
            var points = ImmutableArray.CreateBuilder<Vector2>(source.Length);
            for (var i = 0; i < source.Length; i++)
            {
                var screen = view.DocumentToScreen(new PointD(source[i].X, source[i].Y));
                points.Add(new Vector2((float)screen.X, (float)screen.Y));
            }
            vertices += source.Length;
            lines.Add(new AntsPolyline(points.MoveToImmutable(), polyline.IsClosed));
        }

        Screen = lines.MoveToImmutable();
        VertexCount = vertices;
        IsSimplified = outline.IsTruncated;
        BuildCount++;
    }
}
