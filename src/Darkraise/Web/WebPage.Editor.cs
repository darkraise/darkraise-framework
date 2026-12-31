using System.Numerics;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web;

// The host's editor over the focused text field: opened once the field is painted and on top, moved with it by a scroll, a
// layout or a zoom, hidden while the field is not wholly in view, and closed when the field loses the focus.
public sealed partial class WebPage
{
    private bool _editorWanted;
    private FormFieldState? _editorOpen;
    private FieldEditorPlacement? _editorPlacement;

    // Whether the user went to the field or edited it since the last frame: a field that is not wholly in view, such as a text
    // area longer than the viewport, then has its editor too, when a part of it shows.
    private bool _editorAsked;

    // What the editor was placed in, and whether the field changed behind it since.
    private DisplayList? _editorFrame;
    private DisplayRect _editorField;
    private bool _editorWhole;
    private bool _editorStale;

    // The last key was one that takes an edit back, or does it again.
    private bool _editorUndoes;

    private bool IsEditorHidden => _editorPlacement is { IsHidden: true };

    // The user types into a field, which comes into view as in browsers when its editor is hidden.
    private void AskEditor(FormFieldState field)
    {
        if (_editorOpen != field)
            return;
        _editorAsked = true;
        if (!IsEditorHidden)
            return;
        (_scrollTarget, _scrollTargetIsFragment) = (field.Element, false);
        _paintDirty = true;
    }

    /// <summary>
    /// Brings the field of the host's hidden editor into view, and shows the editor with the next <see cref="Update"/>: for text
    /// the editor takes and does not report yet, as when an input method begins to compose. Does nothing for a field in view.
    /// </summary>
    /// <exception cref="InvalidOperationException">Called off the owner thread.</exception>
    /// <exception cref="ObjectDisposedException">The page was disposed.</exception>
    public void ShowEditedField()
    {
        CheckAccess();
        if (FocusedFrame is { } frame)
            frame.Page.ShowEditedField();
        else if (_editorOpen is { } field)
            AskEditor(field);
    }

    // The field with the focus has no editor, because it was not in view or could not be edited when it took the focus. The
    // next key that edits brings it into view, as in browsers, and its editor with it.
    private bool OpenEditorForKey(Load page, FormFieldState field)
    {
        if (_options.FieldEditor is null || _layoutStopped is not null)
            return false;
        _editorWanted = _editorAsked = true;
        (_scrollTarget, _scrollTargetIsFragment) = (field.Element, false);
        LayOut(page);
        ApplyPendingScroll();
        if (_layout is not { } layout)
            return false;
        SettleAreas(layout);
        if (PaintFrame(page, layout))
            SyncEditor();
        // The host takes the frame with its next update.
        _paintDirty = true;
        return _editorOpen == field;
    }

    private void SyncEditor()
    {
        if (_options.FieldEditor is not { } editor || _frame is not { } frame)
            return;
        FormFieldState? field = _editorWanted && HasFocusPath && OwnField is { IsText: true } focused ? focused : null;
        if (_editorOpen is { } open && open != field)
            CloseEditor();
        if (field is null || _current is not { } page || page.Styles.StyleOf(field.Element) is not { } style)
            return;
        bool isOpen = _editorOpen == field;
        if (isOpen && !_editorStale && ReferenceEquals(frame, _editorFrame))
        {
            _editorAsked &= IsEditorHidden;
            return;
        }
        FormFieldItem? item = frame.Items.OfType<FormFieldItem>().FirstOrDefault(i => i.Element == field.Element);
        if (item is null || EditorBounds(item) is not { } bounds || !Shows(frame, field, bounds, out bool whole))
        {
            // The scroll that was to show it is over: what a later one shows is for the whole field to say.
            _editorAsked = false;
            if (isOpen)
                HideEditor(editor, field, frame);
            return;
        }
        bool isMultiLine = field.Kind == FormFieldKind.TextArea;
        // The caret of a line that begins further in than its field is wide keeps a pixel.
        float indent = isMultiLine ? 0 : Math.Clamp(InlineLayout.Indent(style, bounds.Width), 0, Math.Max(0, bounds.Width - 1));
        var placement = new FieldEditorPlacement(
            bounds with
            {
                X = bounds.X + indent,
                Width = bounds.Width - indent,
            },
            LayoutContext.QueryOf(style),
            DisplayColor.Of(style.Color),
            style.Color(PaintStyles.BackgroundColor),
            isMultiLine,
            field.IsPassword,
            _layout?.Context?.FontOf(style).LineHeight ?? 0,
            _layout?.ScrollerOf(field.Element)?.ScrollY ?? 0,
            style.FieldAlign(),
            TextSpacing.Of(style).Letter,
            style.Keyword(BoxStyles.TextTransform)
        );
        (_editorFrame, _editorField, _editorWhole, _editorAsked) = (frame, bounds, whole, false);
        if (isOpen && !_editorStale && placement == _editorPlacement)
            return;
        (_editorOpen, _editorPlacement, _editorStale) = (field, placement, false);
        editor.OpenEditor(field, placement);
    }

    // Whether a field has its editor: in whole view, or by the middle of what shows of it once the user went there, until it
    // moves. One that grows under what the user types stays where it is.
    private bool Shows(DisplayList frame, FormFieldState field, DisplayRect bounds, out bool whole)
    {
        whole = frame.ShowsWhole(field.Element, bounds);
        if (whole)
            return true;
        if (!frame.ShowsMiddle(field.Element, bounds))
            return false;
        if (_editorAsked)
            return true;
        return _editorOpen == field
            && !IsEditorHidden
            && _editorFrame is { } last
            && (last.Width, last.Height) == (frame.Width, frame.Height)
            && (bounds.X, bounds.Y) == (_editorField.X, _editorField.Y)
            && (!_editorWhole || bounds != _editorField);
    }

    private void HideEditor(IFieldEditorHost editor, FormFieldState field, DisplayList frame)
    {
        _editorFrame = frame;
        if (IsEditorHidden && !_editorStale)
            return;
        float scrollY = _layout?.ScrollerOf(field.Element)?.ScrollY ?? 0;
        (_editorPlacement, _editorStale) = (_editorPlacement! with { ScrollY = scrollY, IsHidden = true }, false);
        editor.OpenEditor(field, _editorPlacement);
    }

    // Where the host's editor lies over a field; null for one that a transform scales or turns, which the page alone draws.
    private DisplayRect? EditorBounds(FormFieldItem item)
    {
        if (_layout is not { } layout || item.Element is not { } element)
            return item.Bounds;
        Matrix3x2 matrix = TextPlaces.MatrixOf(layout, element);
        const float close = 1e-4f;
        bool moves =
            Math.Abs(matrix.M11 - 1) < close
            && Math.Abs(matrix.M22 - 1) < close
            && Math.Abs(matrix.M12) < close
            && Math.Abs(matrix.M21) < close;
        return moves ? item.Bounds with { X = item.Bounds.X + matrix.M31, Y = item.Bounds.Y + matrix.M32 } : null;
    }

    private void CloseEditor()
    {
        if (_editorOpen is not { } open)
            return;
        (_editorOpen, _editorPlacement, _editorFrame) = (null, null, null);
        _options.FieldEditor?.CloseEditor(open);
    }
}
