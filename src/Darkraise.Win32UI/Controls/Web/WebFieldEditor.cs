using Darkraise.Layout.Painting;
using Darkraise.Text.Html.Core;
using Darkraise.Web;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Rectangle = Darkraise.Win32UI.Layout.Rectangle;

namespace Darkraise.Win32UI.Controls.Web;

// The page asks its host to edit the focused text field (plan D14); the relay passes that to whichever editor the
// control holds now, so a test can swap it after the page is made.
public sealed partial class WebView
{
    private readonly EditorRelay _editorRelay;
    private const float MaxEditorLine = 100_000;
    private Control? _editor;
    private FieldEditorPlacement? _editorAt;

    // The field whose text the live editor draws in the page's place.
    private HtmlElement? _edited;

    // Places the live editor over its field's content box, scaled by the zoom.
    internal void AttachEditor(Control editor, HtmlElement field, FieldEditorPlacement placement)
    {
        if (!ReferenceEquals(_editor, editor))
        {
            DetachEditor(_editor);
            _editor = editor;
            Add(editor);
        }
        (_edited, _editorAt) = (field, placement);
        ArrangeEditor();
    }

    internal void DetachEditor(Control? editor)
    {
        if (editor is null || !ReferenceEquals(_editor, editor))
            return;
        (_editor, _edited, _editorAt) = (null, null, null);
        InputRouter? router = (OwnerWindow ?? FindOwnerWindow())?.InputRouter;
        bool focused = router?.FocusedControl is { } control && ReferenceEquals(control, editor);
        Remove(editor);
        // Removing the focused editor leaves the window without a focus; the page's keys go on.
        if (focused && !IsDisposed)
            router!.SetFocus(this, focusVisible: false);
        Invalidate();
    }

    private void ArrangeEditor()
    {
        if (_editor is null || _editorAt is not { } placement)
            return;
        if (_editor is TextBox box)
            box.HostText = TextLookOf(placement);
        _editor.ArrangeOverride(ToControl(placement.Bounds));
        Invalidate();
    }

    // The page's own font, colour and line height, so that the text stays as it was when the editor takes it over.
    private HostTextStyle? TextLookOf(FieldEditorPlacement placement)
    {
        if (_measurer is not { } measurer)
            return null;
        WebTextFont font = measurer.FontOf(measurer.ResolveFont(placement.Font));
        float zoom = (float)_zoom;
        Color color = DisplayListPainter.ToColor(placement.Color);
        // Text the page does not draw is not seen here either; any other keeps a pixel, which fonts and rows need.
        bool drawn = DisplayListPainter.Draws(font.Size);
        float line = placement.LineHeight * zoom;
        return new HostTextStyle(
            string.IsNullOrWhiteSpace(font.Family) ? WebTextMeasurers.DefaultFamily : font.Family,
            drawn ? Math.Max(1, font.Size * zoom) : 1,
            font.FontStyle,
            drawn ? color : color with { A = 0 },
            line >= 1 ? Math.Min(line, MaxEditorLine) : 1
        );
    }

    private sealed class EditorRelay(WebView view) : IFieldEditorHost
    {
        public void OpenEditor(FormFieldState field, FieldEditorPlacement placement) =>
            view.FieldEditor.OpenEditor(field, placement);

        public void CloseEditor(FormFieldState field) => view.FieldEditor.CloseEditor(field);

        public void OpenOptions(FormFieldState field, DisplayRect bounds) => view.FieldEditor.OpenOptions(field, bounds);
    }
}

// The live editor: a borderless text box or text area over the focused field, bound to its value both ways, whose text it
// draws as the page does.
internal sealed class WebFieldEditor(WebView view) : IFieldEditorHost
{
    private TextBox? _box;
    private FormFieldState? _field;
    private bool _syncing;

    // The selection the page had when the editor last took it: until the page has another, the user's own stays.
    private (int Start, int End) _taken;

    public void OpenEditor(FormFieldState field, FieldEditorPlacement placement)
    {
        bool opened = !ReferenceEquals(_field, field) || _box is null;
        if (opened)
        {
            Close();
            _field = field;
            _box = placement.IsMultiLine ? new Textarea() : new TextBox { IsPassword = placement.IsPassword };
            _box.Flat = true;
            _box.TextChanged += text =>
            {
                if (_syncing || view.Page is not { } page || !ReferenceEquals(_field, field) || _box is not { } box)
                    return;
                page.SetFieldValue(field, text, box.CaretIndex);
                _taken = (field.SelectionStart, field.SelectionEnd);
                view.Pump();
            };
            _box.HostKeyDown = view.EditorKeyDown;
            _box.HostKeyUp = view.ReleaseKey;
        }
        TextBox box = _box!;
        (int Start, int End) selection = (field.SelectionStart, field.SelectionEnd);
        bool selects = opened || selection != _taken || box.Text != field.Value;
        _syncing = true;
        try
        {
            if (box.Text != field.Value)
                box.Text = field.Value;
            // An input method composing at the caret would be cut off by setting the same selection again.
            if (selects && box.SelectedRange != selection)
                box.Select(selection.Start, selection.End - selection.Start);
            _taken = selection;
        }
        finally
        {
            _syncing = false;
        }
        view.AttachEditor(box, field.Element, placement);
        box.Focus();
        if (selects)
            box.ScrollToCaret();
    }

    public void CloseEditor(FormFieldState field)
    {
        if (ReferenceEquals(_field, field))
            Close();
    }

    public void OpenOptions(FormFieldState field, DisplayRect bounds) => view.OpenSelectPopup(field, view.ToControl(bounds));

    private void Close()
    {
        if (_box is { } box)
        {
            view.DetachEditor(box);
            box.Dispose();
        }
        _box = null;
        _field = null;
    }
}
