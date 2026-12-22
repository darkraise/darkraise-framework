using Darkraise.Layout.Painting;
using Darkraise.Web;
using Darkraise.Win32UI.Core;
using Rectangle = Darkraise.Win32UI.Layout.Rectangle;

namespace Darkraise.Win32UI.Controls.Web;

// The page asks its host to edit the focused text field (plan D14); the relay passes that to whichever editor the
// control holds now, so a test can swap it after the page is made.
public sealed partial class WebView
{
    private readonly EditorRelay _editorRelay;
    private Control? _editor;
    private DisplayRect _editorAt;

    // Places the live editor over its field's content box, scaled by the zoom.
    internal void AttachEditor(Control editor, FieldEditorPlacement placement)
    {
        if (!ReferenceEquals(_editor, editor))
        {
            DetachEditor(_editor);
            _editor = editor;
            Add(editor);
        }
        _editorAt = placement.Bounds;
        ArrangeEditor();
    }

    internal void DetachEditor(Control? editor)
    {
        if (editor is null || !ReferenceEquals(_editor, editor))
            return;
        _editor = null;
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
        if (_editor is null)
            return;
        Rectangle at = ToControl(_editorAt);
        _editor.ArrangeOverride(at);
        Invalidate();
    }

    // Tab or Shift+Tab pressed in the live editor: the page's focus order goes on from the field (UX-3).
    internal void EditorTab(bool reverse)
    {
        PressKey("Tab", reverse ? WebModifiers.Shift : WebModifiers.None);
        // Without a focused element the focus has left the control, to where MoveFocusOut put it.
        if (
            _page?.FocusedElement is not null
            && _page.FocusedField is not { Kind: FormFieldKind.TextField or FormFieldKind.TextArea }
        )
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.SetFocus(this, focusVisible: true);
    }

    private sealed class EditorRelay(WebView view) : IFieldEditorHost
    {
        public void OpenEditor(FormFieldState field, FieldEditorPlacement placement) =>
            view.FieldEditor.OpenEditor(field, placement);

        public void CloseEditor(FormFieldState field) => view.FieldEditor.CloseEditor(field);

        public void OpenOptions(FormFieldState field, DisplayRect bounds) => view.FieldEditor.OpenOptions(field, bounds);
    }
}

// The live editor: a borderless text box or text area over the focused field, bound to its value both ways. Its text
// takes the theme's font and colours, not the page's (a gap left to the Windows bring-up).
internal sealed class WebFieldEditor(WebView view) : IFieldEditorHost
{
    private const int VkTab = 0x09;
    private const int VkShift = 0x10;

    private TextBox? _box;
    private FormFieldState? _field;
    private bool _syncing;

    public void OpenEditor(FormFieldState field, FieldEditorPlacement placement)
    {
        if (!ReferenceEquals(_field, field) || _box is null)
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
                view.Pump();
            };
            _box.KeyInterceptor = key =>
            {
                if (key != VkTab)
                    return false;
                view.EditorTab(InputState.IsKeyDown(VkShift));
                return true;
            };
        }
        _syncing = true;
        try
        {
            if (_box.Text != field.Value)
                _box.Text = field.Value;
            // An input method composing at the caret would be cut off by setting the same selection again.
            if (_box.SelectedRange != (field.SelectionStart, field.SelectionEnd))
                _box.Select(field.SelectionStart, field.SelectionEnd - field.SelectionStart);
        }
        finally
        {
            _syncing = false;
        }
        view.AttachEditor(_box, placement);
        _box.Focus();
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
