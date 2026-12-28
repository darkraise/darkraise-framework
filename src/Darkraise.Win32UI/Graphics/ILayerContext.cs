using Darkraise.Layout.Painting;

namespace Darkraise.Win32UI.Graphics;

/// <summary>
/// A context that can paint a part of a drawing into a picture of its own and draw that with effects. Every method takes the
/// transform and the clips in force.
/// </summary>
internal interface ILayerContext
{
    /// <summary>
    /// A transparent picture of <paramref name="bounds"/>, to be drawn into with this context's transform and without its clips,
    /// or null when none can be made.
    /// </summary>
    ILayerPicture? OpenLayer(RectangleF bounds);

    /// <summary>What this context shows inside <paramref name="bounds"/> so far, or null when it cannot be read.</summary>
    ILayerPicture? CopyBackdrop(RectangleF bounds);

    /// <summary>
    /// Draws a picture where it was opened. It must have been opened on this context, or be drawn on one opened from there.
    /// Effects that fail are left out.
    /// </summary>
    void DrawLayer(ILayerPicture picture, LayerPaint paint);
}

/// <summary>A picture made by an <see cref="ILayerContext"/>. Nothing is drawn into it once it has been drawn itself.</summary>
internal interface ILayerPicture : IDisposable
{
    IDrawingContext Context { get; }
}

/// <summary>How a picture is drawn: through the filters, then with the blend mode or the composition.</summary>
internal sealed record LayerPaint
{
    internal static readonly LayerPaint Plain = new();

    public IReadOnlyList<DisplayFilter> Filters { get; init; } = [];

    /// <summary>Whether a blur takes the picture's edge for what is past it, and not nothing.</summary>
    public bool ExtendsEdges { get; init; }

    public float Opacity { get; init; } = 1;

    /// <summary>What of the result can be seen, where the caller knows: no more is worked on.</summary>
    public RectangleF? Visible { get; init; }

    public DisplayBlend Blend { get; init; }

    /// <summary>For the <see cref="DisplayBlend.Normal"/> blend mode.</summary>
    public LayerComposition Composition { get; init; }
}

/// <summary>What is left of a picture and of what is under it. All but <see cref="Over"/> count for all the clips leave.</summary>
internal enum LayerComposition
{
    Over,

    /// <summary>What is under the picture, where the picture is.</summary>
    KeepUnder,

    /// <summary>The picture where something is under it.</summary>
    Inside,

    /// <summary>The picture where nothing is under it.</summary>
    Outside,

    /// <summary>Each where the other is not.</summary>
    Either,
}
