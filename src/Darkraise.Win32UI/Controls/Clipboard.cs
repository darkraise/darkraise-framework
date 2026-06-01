namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout;

/// <summary>
/// Composite "click to copy" widget — mirrors the web template's
/// <c>&lt;Clipboard&gt;</c>. Renders a read-only text field with a copy
/// button on the right; copying writes the text to the system clipboard.
/// </summary>
/// <remarks>
/// System clipboard interop in Win32UI lives under
/// <see cref="Darkraise.Win32UI.Automation.Input.Clipboard"/> (full
/// namespace path). This control's <see cref="Copy"/> method calls into
/// the existing static helper.
/// </remarks>
public class Clipboard : Panel
{
    public Clipboard()
    {
        Padding = new Padding(0);
        Layout = new StackLayout(Orientation.Horizontal, 0) { Align = StackAlign.Stretch };

        _display = new TextBox { Width = 200, IsReadOnly = true };
        _copyBtn = new Button
        {
            Text = "Copy",
            Variant = ButtonVariant.Outline,
            Width = 64,
        };
        _copyBtn.Click += Copy;

        Add(_display);
        Add(_copyBtn);
    }

    private readonly TextBox _display;
    private readonly Button _copyBtn;

    public string Text
    {
        get => _display.Text;
        set => _display.Text = value;
    }

    public event System.Action? Copied;

    public void Copy()
    {
        // Defensive: catch failures from the clipboard interop so a
        // clipboard-locked OS state doesn't crash the app. We use the
        // Darkraise.Automation.Input.Clipboard static helper from the core
        // Darkraise project — it's the canonical clipboard API. Wrap in
        // try/catch because OpenClipboard occasionally fails when another
        // app holds the lock.
        try
        {
            Darkraise.Automation.Input.Clipboard.Text = Text;
            Copied?.Invoke();
        }
        catch
        { /* clipboard busy — silent failure matches web clipboard semantics */
        }
    }
}
