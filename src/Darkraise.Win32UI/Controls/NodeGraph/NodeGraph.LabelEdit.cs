namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public partial class NodeGraph
{
    [ThemeExempt("width of the inline editor over an edge label, in screen pixels")]
    internal const float EdgeLabelEditorWidth = 120f;

    [ThemeExempt("smallest inline editor, in screen pixels, so a tiny node still gets a usable field")]
    private const int LabelEditorMinWidth = 60;

    [ThemeExempt("smallest inline editor height, in screen pixels")]
    private const int LabelEditorMinHeight = 24;

    private TextBox? _labelEditor;

    private GraphNode? _labelEditNode;

    private GraphEdge? _labelEditEdge;

    private GraphAnnotation? _labelEditAnnotation;

    private string? _labelEditPrevious;

    /// <summary>
    /// Raised when an inline edit commits a string different from the one it started with. Raised
    /// after the model's own <see cref="NodeLabelChanged"/> (or the edge's restyle), so a consumer
    /// that replaces the object by id inside that event receives here the instance that was edited.
    /// </summary>
    public event EventHandler<GraphLabelEditedEventArgs>? LabelEdited;

    public bool IsEditingLabel => _labelEditor is not null;

    internal TextBox? LabelEditorForTests => _labelEditor;

    /// <summary>
    /// Where a node's label lives, in graph units. A shape has always had a caption rectangle of its
    /// own; a template node has one now too, as soon as its name is outside the box. Anything else
    /// edits over the whole node, which is where the built-in card draws its name and the only
    /// honest answer for custom content.
    /// </summary>
    internal GraphBounds LabelRectFor(GraphNode node)
    {
        if (node.Shape is not null || HasOutsideLabel(node))
        {
            var rect = CaptionRect(node);
            return new GraphBounds(node.X + rect.X, node.Y + rect.Y, rect.Width, rect.Height);
        }

        return new GraphBounds(node.X, node.Y, node.EffectiveWidth, node.EffectiveHeight);
    }

    public void BeginLabelEdit(GraphNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (!Options.Interaction.Interactive || !node.LabelEditable || !IsStillInGraph(node))
            return;

        OpenLabelEditor(node, null, null, node.Label);
    }

    public void BeginLabelEdit(GraphEdge edge)
    {
        ArgumentNullException.ThrowIfNull(edge);

        // An edge with no route (a hidden or missing endpoint) has nowhere to put the editor;
        // opening one would take focus into an invisible field.
        if (
            !Options.Interaction.Interactive
            || !edge.LabelEditable
            || !IsStillInGraph(edge)
            || !EdgeEndpointsVisible(edge)
            || PathFor(edge) is null
        )
            return;

        OpenLabelEditor(null, edge, null, edge.Label);
    }

    /// <summary>
    /// Edits the annotation's caption in a single-line field over its top-left corner. Annotations
    /// carry no LabelEditable flag: the host decides which ones to offer for editing.
    /// </summary>
    public void BeginLabelEdit(GraphAnnotation annotation)
    {
        ArgumentNullException.ThrowIfNull(annotation);
        if (!Options.Interaction.Interactive || !annotation.Visible || !IsStillInGraph(annotation))
            return;

        OpenLabelEditor(null, null, annotation, annotation.Text);
    }

    private void OpenLabelEditor(GraphNode? node, GraphEdge? edge, GraphAnnotation? annotation, string? current)
    {
        // One editor at a time: a second double-click commits whatever the first one holds, the
        // way clicking elsewhere would through focus loss.
        CommitLabelEdit();

        // Win32 delivers the press before the double-click, so a drag or marquee is already armed
        // on this very object; the editor must not open inside it.
        CancelActiveGesture();

        _labelEditNode = node;
        _labelEditEdge = edge;
        _labelEditAnnotation = annotation;
        _labelEditPrevious = current;

        var editor = new TextBox { Text = current ?? "" };
        _labelEditor = editor;
        editor.Submitted += CommitLabelEdit;
        editor.Cancelled += CancelLabelEdit;
        editor.FocusLost += CommitLabelEdit;
        Overlay.Add(editor);
        PlaceLabelEditor();
        editor.Focus();
        editor.Select(0, editor.Text.Length);
        Invalidate();
    }

    /// <summary>
    /// Screen placement from the graph-space label rectangle; re-run on every viewport change and
    /// node move. Ends with an explicit arrange: the overlay layer runs no layout of its own, and a
    /// TextBox only creates its native EDIT — the thing that actually receives keystrokes — from
    /// <see cref="Control.ArrangeOverride"/>. Setting the bounds through the properties alone would
    /// leave a field that paints but cannot be typed into (the same creation trigger
    /// InlineEditorHost and DataGrid use).
    /// </summary>
    private void PlaceLabelEditor()
    {
        if (_labelEditor is not { } editor)
            return;

        if (_labelEditNode is { } node)
        {
            var rect = LabelRectFor(node);
            var topLeft = GraphToScreen(rect.X, rect.Y);
            editor.X = (int)MathF.Round(topLeft.X);
            editor.Y = (int)MathF.Round(topLeft.Y);
            editor.Width = Math.Max(LabelEditorMinWidth, (int)MathF.Round(rect.Width * Viewport.Zoom));
            editor.Height = Math.Max(LabelEditorMinHeight, (int)MathF.Round(rect.Height * Viewport.Zoom));
        }
        else if (_labelEditEdge is { } edge && PathFor(edge) is { } path)
        {
            var anchor = GraphToScreen(path.LabelAnchor.X, path.LabelAnchor.Y);
            editor.Width = (int)EdgeLabelEditorWidth;
            editor.Height = LabelEditorMinHeight;
            editor.X = (int)MathF.Round(anchor.X - EdgeLabelEditorWidth / 2f);
            editor.Y = (int)MathF.Round(anchor.Y - LabelEditorMinHeight / 2f);
        }
        else if (_labelEditAnnotation is { } annotation)
        {
            var topLeft = GraphToScreen(annotation.X, annotation.Y);
            editor.X = (int)MathF.Round(topLeft.X);
            editor.Y = (int)MathF.Round(topLeft.Y);
            editor.Width = Math.Max(LabelEditorMinWidth, (int)MathF.Round(annotation.Width * Viewport.Zoom));
            editor.Height = LabelEditorMinHeight;
        }
        else
        {
            return;
        }

        editor.ArrangeOverride(new Rectangle(editor.X, editor.Y, editor.Width, editor.Height));
    }

    /// <summary>Apply the editor's text to the target and close. Safe to call with no editor open.</summary>
    public void CommitLabelEdit()
    {
        if (_labelEditor is not { } editor)
            return;

        string text = editor.Text;
        var node = _labelEditNode;
        var edge = _labelEditEdge;
        var annotation = _labelEditAnnotation;
        string? previous = _labelEditPrevious;
        CloseLabelEditor();

        if (text == (previous ?? ""))
            return;

        if (node is not null)
            node.Label = text;
        else if (edge is not null)
            edge.Label = text;
        else if (annotation is not null)
            annotation.Text = text;
        LabelEdited?.Invoke(this, new GraphLabelEditedEventArgs(node, edge, previous, text, annotation));
    }

    /// <summary>Close without writing. Safe to call with no editor open.</summary>
    public void CancelLabelEdit() => CloseLabelEditor();

    private void CloseLabelEditor()
    {
        if (_labelEditor is not { } editor)
            return;

        // Null the field before removing: Remove disposes the TextBox, which can raise FocusLost,
        // which would re-enter CommitLabelEdit — and find nothing to commit.
        _labelEditor = null;
        _labelEditNode = null;
        _labelEditEdge = null;
        _labelEditAnnotation = null;
        _labelEditPrevious = null;
        editor.Submitted -= CommitLabelEdit;
        editor.Cancelled -= CancelLabelEdit;
        editor.FocusLost -= CommitLabelEdit;

        // Keyboard focus goes back to the canvas before the field is disposed, or the router keeps
        // pointing at a dead control and Delete, the arrows and Escape are lost until the next click.
        // The handlers are already detached, so the resulting focus-lost cannot re-enter here.
        if ((OwnerWindow ?? FindOwnerWindow())?.InputRouter is { } router && ReferenceEquals(router.FocusedControl, editor))
            router.SetFocus(this, focusVisible: false);

        Overlay.Remove(editor);
        Invalidate();
    }

    /// <summary>The editor's target left the graph: nothing to write to, so the edit is dropped.</summary>
    private void PruneLabelEditor()
    {
        if (_labelEditNode is { } node && !IsStillInGraph(node))
            CancelLabelEdit();
        else if (_labelEditEdge is { } edge && !IsStillInGraph(edge))
            CancelLabelEdit();
        else if (_labelEditAnnotation is { } annotation && !IsStillInGraph(annotation))
            CancelLabelEdit();
    }
}
