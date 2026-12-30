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

    // The field whose text the live editor draws in the page's place; null while the editor is hidden.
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
        (_edited, _editorAt) = (placement.IsHidden ? null : field, placement);
        // Not Visible: a control that is not visible loses the focus, and with it the keys, the composition and the caret.
        editor.Opacity = placement.IsHidden ? 0 : 1;
        editor.IsHitTestVisible = !placement.IsHidden;
        ArrangeEditor();
    }

    internal void DetachEditor(Control? editor)
    {
        if (editor is null || !ReferenceEquals(_editor, editor))
            return;
        (_editor, _edited, _editorAt) = (null, null, null);
        InputRouter? router = (OwnerWindow ?? FindOwnerWindow())?.InputRouter;
        bool focused = router?.FocusedControl is { } control && ReferenceEquals(control, editor);
        // A drag of the editor's own scrollbar ends with it: the page never heard of that press.
        if (_held.Count == 0 && editor.HasMouseCapture)
            editor.ReleaseMouseCapture();
        Detach(editor);
        // Removing the focused editor leaves the window without a focus; the page's keys go on. Only a press asks for the
        // keyboard: a scroll or a new layout closes the editor too, whichever window the user is in.
        if (focused && !IsDisposed)
        {
            if (router!.IsDispatchingPress)
                router.SetFocus(this, focusVisible: false);
            else
                router.RestoreFocus(this, focusVisible: false);
        }
        // The release of a press that began in the editor comes here, for the page.
        if (_held.Count > 0 && !IsDisposed && !HasMouseCapture)
            CaptureMouse();
        Invalidate();
    }

    /// <inheritdoc/>
    protected internal override void OnGotFocus()
    {
        base.OnGotFocus();
        // The editor a script opened while the focus was elsewhere takes it now, once this change of focus is over.
        if (_editor is not null)
            Host.Post(() =>
            {
                if (IsFocused && _editor is { } editor)
                    (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.SetFocus(editor);
            });
    }

    // Whether the keyboard is the page's: nothing else in the window has the focus.
    internal bool HoldsFocus =>
        (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.FocusedControl is not { } focused
        || ReferenceEquals(focused, this)
        || ReferenceEquals(focused, _editor);

    private bool IsEditorHidden => _editorAt is { IsHidden: true };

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
            line >= 1 ? Math.Min(line, MaxEditorLine) : 1,
            placement.Align,
            Math.Clamp(placement.LetterSpacing * zoom, -MaxEditorLine, MaxEditorLine),
            placement.TextTransform switch
            {
                "uppercase" => HostTextCase.Upper,
                "lowercase" => HostTextCase.Lower,
                _ => HostTextCase.AsTyped,
            }
        );
    }

    private sealed class EditorRelay(WebView view) : IFieldEditorHost
    {
        public void OpenEditor(FormFieldState field, FieldEditorPlacement placement) =>
            view.FieldEditor.OpenEditor(field, placement);

        public void CloseEditor(FormFieldState field) => view.FieldEditor.CloseEditor(field);

        public bool ScrollEditor(FormFieldState field, float deltaX, float deltaY) =>
            view.FieldEditor.ScrollEditor(field, deltaX, deltaY);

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

    // Where the page has a text area's text, in CSS pixels, and the editor's first line there.
    private float _scrollY;
    private int _firstLine;
    private float _line = 1;

    public void OpenEditor(FormFieldState field, FieldEditorPlacement placement)
    {
        // Windows' EDIT hides its text, or not, for as long as it lives: a password shown by the page's own button needs another.
        bool opened = !ReferenceEquals(_field, field) || _box is null || _box.IsPassword != placement.IsPassword;
        if (opened)
        {
            Close();
            _field = field;
            // The dot is the one the page paints.
            _box = placement.IsMultiLine
                ? new Textarea()
                : new TextBox { IsPassword = placement.IsPassword, PasswordChar = '\u2022' };
            _box.Flat = true;
            _box.TextChanged += text =>
            {
                if (_syncing || view.Page is not { } page || !ReferenceEquals(_field, field) || _box is not { } box)
                    return;
                bool edits = field.Value != text;
                int caret = box.CaretIndex;
                page.SetFieldValue(field, text, caret);
                // What the page was told, not what it has: a selection its scripts made of the edit is newer.
                if (edits)
                    _taken = (caret, caret);
                TellScroll();
                view.Pump();
            };
            // The text area scrolls itself after its caret, which the next key, its release or the pointer finds.
            _box.HostKeyDown = key =>
            {
                TellState();
                return view.EditorKeyDown(key);
            };
            _box.HostKeyUp = key =>
            {
                TellState();
                view.ReleaseKey(key);
            };
            _box.HostPointer = input =>
            {
                TellState();
                return view.EditorPointer(input);
            };
            _box.PasteInterceptor = text =>
            {
                _box?.InsertText(Pasted(text, placement.IsMultiLine));
                return true;
            };
        }
        TextBox box = _box!;
        // The page draws the field while the editor is hidden, and a script may read what is selected in it.
        if (placement.IsHidden)
            TellSelection();
        (int Start, int End) selection = (field.SelectionStart, field.SelectionEnd);
        bool replaces = opened || box.Text != field.Value;
        bool selects = replaces || selection != _taken;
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
        // Asked first: an editor this one takes the place of loses the focus to the view.
        // One that only follows its field takes no keyboard from another window.
        bool takesFocus = opened ? view.HoldsFocus : view.IsFocused;
        view.AttachEditor(box, field.Element, placement);
        // A row of the editor is a line of the page.
        _line = Math.Max(1, placement.LineHeight);
        if (takesFocus)
            box.Focus();
        if (box is Textarea area && (replaces || placement.ScrollY != _scrollY))
        {
            area.ScrollToLine((int)Math.Round(placement.ScrollY / _line));
            (_scrollY, _firstLine) = (placement.ScrollY, area.FirstLine);
        }
    }

    // Text as Chrome pastes it: a text area takes its line breaks, a single line a space for each and none for the last.
    internal static string Pasted(string text, bool isMultiLine)
    {
        text = WebView.LineFeeds(text);
        return isMultiLine ? text : text.TrimEnd('\n').Replace('\n', ' ');
    }

    private void TellState()
    {
        TellSelection();
        TellScroll();
    }

    // What the user selected, unless a script has given the field another text or selection since the editor took it.
    private void TellSelection()
    {
        if (
            _box is not { } box
            || _field is not { } field
            || view.Page is not { } page
            || (field.SelectionStart, field.SelectionEnd) != _taken
            || box.Text != field.Value
        )
            return;
        (int start, int end) = box.SelectedRange;
        if ((start, end) == _taken)
            return;
        page.SetFieldSelection(field, start, end);
        _taken = (field.SelectionStart, field.SelectionEnd);
    }

    // Only a move of the editor's own: the page may stand between two lines, where the editor cannot.
    private void TellScroll()
    {
        if (_box is not Textarea area || _field is not { } field || view.Page is not { } page || area.FirstLine == _firstLine)
            return;
        _firstLine = area.FirstLine;
        _scrollY = page.SetFieldScroll(field, _firstLine * _line);
    }

    public void CloseEditor(FormFieldState field)
    {
        if (ReferenceEquals(_field, field))
            Close();
    }

    public bool ScrollEditor(FormFieldState field, float deltaX, float deltaY)
    {
        if (!ReferenceEquals(_field, field) || _box is not Textarea area || !area.ScrollByLines(deltaY / LinePixels))
            return false;
        TellScroll();
        return true;
    }

    // Three lines to a notch of the wheel, as the page's own 48 pixels (UX-1).
    private const float LinePixels = 16;

    public void OpenOptions(FormFieldState field, DisplayRect bounds) => view.OpenSelectPopup(field, view.ToControl(bounds));

    private void Close()
    {
        if (_box is { } box)
        {
            TellSelection();
            view.DetachEditor(box);
            // A page's input handler can close the editor from inside its EDIT's window procedure.
            if (box.IsReportingChange)
                view.Host.Post(box.Dispose);
            else
                box.Dispose();
        }
        _box = null;
        _field = null;
    }
}
