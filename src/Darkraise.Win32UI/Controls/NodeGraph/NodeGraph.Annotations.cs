namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

public partial class NodeGraph
{
    /// <summary>
    /// An annotation changed something the canvas paints. Annotations carry no routed geometry, so
    /// unlike a node move this evicts no cache — a repaint is the whole of the response.
    /// </summary>
    internal void OnAnnotationChanged(GraphAnnotation annotation) => Invalidate();

    private GraphAnnotationCollection? _annotations;

    /// <summary>
    /// The annotation layer, painted behind the edges. Created on first use, so a graph that never
    /// annotates allocates nothing and the constructor stays untouched. (<see cref="Overlay"/> uses
    /// the same lazy idiom but not the same effect — the constructor forces it.)
    /// </summary>
    public GraphAnnotationCollection Annotations => _annotations ??= new GraphAnnotationCollection(this);

    /// <summary>Raised after an annotation joins the graph. See <see cref="NodeAdded"/>.</summary>
    public event EventHandler<GraphAnnotationEventArgs>? AnnotationAdded;

    /// <summary>Raised after an annotation leaves the graph.</summary>
    public event EventHandler<GraphAnnotationEventArgs>? AnnotationRemoved;

    /// <summary>
    /// An annotation was activated — a double-click on the same target a press selects: its border
    /// or caption band, or the body of one already selected. The consumer opens whatever editor the
    /// annotation stands for. The active gesture is already cancelled when this fires, for the same
    /// reason the node path cancels one: the press Win32 delivered first armed a drag and took
    /// capture, and a consumer that opens a modal here never sees the matching mouse-up.
    /// </summary>
    public event EventHandler<GraphAnnotationEventArgs>? AnnotationActivated;

    internal void OnAnnotationAdded(GraphAnnotation annotation)
    {
        Invalidate();
        AnnotationAdded?.Invoke(this, new GraphAnnotationEventArgs(annotation));
    }

    internal void OnAnnotationRemoved(GraphAnnotation annotation)
    {
        // Before the selection is announced, as node removal does: a handler must not observe a
        // gesture still armed on an object that has already left the collection.
        PruneGesture();

        if (ReferenceEquals(_selectedAnnotation, annotation))
        {
            annotation.Selected = false;
            _selectedAnnotation = null;
            RaiseSelectionChanged();
        }

        Invalidate();
        AnnotationRemoved?.Invoke(this, new GraphAnnotationEventArgs(annotation));
    }

    [ThemeExempt("annotation geometry - the inset of the caption from the rectangle, in graph units")]
    private const float AnnotationTextInset = 6f;

    [ThemeExempt("annotation geometry - border weight while selected, deliberately heavier than at rest")]
    private const float AnnotationSelectedBorderWidth = 2f;

    [ThemeExempt("annotation geometry - border weight at rest")]
    private const float AnnotationBorderWidth = 1f;

    internal int AnnotationPaintCountForTests { get; private set; }

    internal int AnnotationHandlePaintCountForTests { get; private set; }

    /// <summary>
    /// Paint the annotation layer. Called from <see cref="OnPaintContent"/> between the background
    /// and the edges, inside the viewport transform that method has already established — so these
    /// coordinates are graph units, exactly like a node's.
    /// </summary>
    private void PaintAnnotations(IDrawingContext ctx)
    {
        AnnotationHandlePaintCountForTests = 0;
        if (_annotations is null)
            return;

        foreach (var annotation in _annotations)
        {
            if (!annotation.Visible)
                continue;

            // One painter for the canvas and for any preview outside it. Duplicating the body here
            // is what would let a preview drift away from what the graph actually draws.
            GraphAnnotationPainter.Paint(ctx, annotation, Tokens, annotation.Selected, AnnotationSelectedBorderWidth);

            // Graph space under the viewport transform, so the grips scale with zoom exactly as
            // a node's resize grips do.
            if (annotation.Selected && annotation.Resizable && Options.Interaction.Interactive)
                foreach (var handle in Enum.GetValues<GraphAnnotationHandle>())
                {
                    var centre = AnnotationHandlePosition(annotation, handle);
                    float r = ResizeHandleVisualRadius;
                    ctx.FillRectangle(centre.X - r, centre.Y - r, r * 2f, r * 2f, Tokens.Primary.Base);
                    ctx.DrawRectangle(centre.X - r, centre.Y - r, r * 2f, r * 2f, Tokens.Border, AnnotationBorderWidth);
                    AnnotationHandlePaintCountForTests++;
                }

            AnnotationPaintCountForTests++;
        }
    }

    [ThemeExempt("hit geometry - the on-screen width of the band that counts as grabbing the border")]
    private const float AnnotationGrabScreenBand = 8f;

    /// <summary>
    /// The height of the caption band that a press hits, derived from where the caption is
    /// actually drawn so the two cannot drift apart. Graph-space on purpose: it tracks drawn
    /// geometry, which scales with the canvas, unlike the border band.
    /// </summary>
    /// <remarks>
    /// Per annotation, not per theme. A note can set its own <see cref="GraphAnnotation.FontSize"/>,
    /// and a band computed from <c>Tokens.FontSizeCaption</c> alone would be too short to grab a
    /// note whose caption is larger than the theme's — which is exactly the drift the summary above
    /// promises cannot happen.
    /// </remarks>
    private static float AnnotationCaptionBandFor(GraphAnnotation annotation, ThemeTokens tokens) =>
        GraphAnnotationPainter.TextInset * 2f + (annotation.FontSize ?? tokens.FontSizeCaption);

    /// <summary>
    /// Where that band starts, in graph units, derived from where the painter puts the caption.
    /// </summary>
    /// <remarks>
    /// The painter lays the caption out inside a rect inset by <see cref="GraphAnnotationPainter.TextInset"/>
    /// on every edge and lets DrawText align it there (0 near, 1 centre, 2 far). The band wraps the
    /// text with one inset of slack on each side, and that slack cancels against the painter's, so
    /// the band ends up placed against the FULL height. Pinned to the top edge instead, the band
    /// would stop covering a centred or bottom caption and a press on the visible text would fall
    /// through to the canvas and start a marquee over the annotation it was aimed at.
    /// </remarks>
    private static float AnnotationCaptionBandTopFor(GraphAnnotation annotation, ThemeTokens tokens)
    {
        float band = AnnotationCaptionBandFor(annotation, tokens);
        return annotation.TextVAlign switch
        {
            1 => annotation.Y + (annotation.Height - band) / 2f,
            2 => annotation.Y + annotation.Height - band,
            _ => annotation.Y,
        };
    }

    /// <summary>
    /// The topmost annotation whose border band or caption band contains a screen point, or null.
    /// <para/>
    /// The INTERIOR deliberately does not hit. An annotation is usually large, and claiming its
    /// whole area would swallow the pan and marquee gestures that start on blank canvas — which,
    /// once a canvas is annotated, is most of it. Tested in reverse order so the annotation painted
    /// last, and therefore visibly on top, wins the point, the same discipline
    /// <see cref="EdgeAt"/> follows.
    /// </summary>
    internal GraphAnnotation? AnnotationAt(float screenX, float screenY)
    {
        if (_annotations is null)
            return null;

        var p = ScreenToGraph(screenX, screenY);

        // Divided by the zoom for the same reason EdgeAt divides its tolerance: the band is a
        // promise about how close the POINTER is on screen, and a band fixed in graph units shrinks
        // to nothing exactly when the graph is zoomed out far enough to need it.
        float band = AnnotationGrabScreenBand / Viewport.Zoom;

        for (int i = _annotations.Count - 1; i >= 0; i--)
        {
            var annotation = _annotations[i];
            if (!annotation.Visible)
                continue;

            float left = annotation.X;
            float top = annotation.Y;
            float right = left + annotation.Width;
            float bottom = top + annotation.Height;

            if (p.X < left - band || p.X > right + band)
                continue;
            if (p.Y < top - band || p.Y > bottom + band)
                continue;

            bool onBorder = p.X <= left + band || p.X >= right - band || p.Y <= top + band || p.Y >= bottom - band;

            if (onBorder)
                return annotation;

            // The painter stops before the caption when there is no text, so claiming a band here
            // would grab a strip of plain backdrop — and away from the top edge, where the border
            // band no longer hides it, that is a marquee the user cannot start.
            if (string.IsNullOrEmpty(annotation.Text))
                continue;

            float captionBand = AnnotationCaptionBandFor(annotation, Tokens);
            float captionTop = AnnotationCaptionBandTopFor(annotation, Tokens);

            if (p.Y >= captionTop && p.Y <= captionTop + captionBand)
                return annotation;
        }

        return null;
    }

    private GraphAnnotation? _selectedAnnotation;

    /// <summary>
    /// The selected annotation, or null. Single rather than a list: nothing multi-selects
    /// annotations, and a third membership list would have to be threaded through SelectAll, the
    /// marquee, deletion and every prune for a use nobody has. It would also be actively wrong in
    /// the marquee, which selects by intersection — a backdrop rectangle covers a large region, so
    /// almost every marquee drawn inside a framed area would drag the frame in with it.
    /// </summary>
    public GraphAnnotation? SelectedAnnotation => _selectedAnnotation;

    /// <summary>
    /// Select an annotation, or pass null to select none. Selecting one clears the node and edge
    /// selection: the properties panel a consumer builds on <see cref="SelectionChanged"/> shows one
    /// thing at a time, and leaving both selected would make "delete the selection" ambiguous.
    /// <para/>
    /// Note what the rule is and is not: nodes and edges still co-select freely. The line drawn here
    /// is that BACKDROP is never mixed with content, which is the same distinction
    /// <see cref="GraphAnnotation"/> exists to draw.
    /// </summary>
    public void SelectAnnotation(GraphAnnotation? annotation)
    {
        if (annotation is not null && (!annotation.Selectable || !ReferenceEquals(Annotations[annotation.Id], annotation)))
            return;

        bool alreadySelected = ReferenceEquals(_selectedAnnotation, annotation);
        bool hasNodesOrEdges = SelectedNodes.Count > 0 || SelectedEdges.Count > 0;
        if (alreadySelected && !hasNodesOrEdges)
            return;

        // BEFORE the assignment, never after: DeselectAllCore clears the annotation selection as
        // well as the node and edge lists, so assigning first and clearing second would wipe the
        // annotation that was just selected.
        DeselectAllCore();

        if (annotation is not null)
        {
            annotation.Selected = true;
            _selectedAnnotation = annotation;
        }

        Invalidate();
        RaiseSelectionChanged();
    }

    /// <summary>
    /// Drop the annotation selection without announcing it, reporting whether anything changed.
    /// Every caller already raises <see cref="SelectionChanged"/> itself, and several decide whether
    /// to raise it from a membership comparison that knows nothing about annotations — so the return
    /// value is not optional bookkeeping, it is what keeps those paths from dropping the annotation
    /// silently.
    /// </summary>
    internal bool DeselectAnnotationCore()
    {
        if (_selectedAnnotation is not { } annotation)
            return false;

        annotation.Selected = false;
        _selectedAnnotation = null;
        return true;
    }

    /// <summary>The selected annotation, if it may be deleted. Used by <see cref="DeleteSelection"/>.</summary>
    private GraphAnnotation? DeletableSelectedAnnotation =>
        _selectedAnnotation is { Deletable: true } annotation ? annotation : null;
}
