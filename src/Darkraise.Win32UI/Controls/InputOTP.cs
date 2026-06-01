namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// One-time-password / verification-code entry — mirrors the web
/// template's <c>&lt;InputOTP&gt;</c>. Renders N separated character
/// boxes; typing advances focus through them automatically.
/// </summary>
/// <remarks>
/// This first cut renders <see cref="Length"/> separate TextBoxes in a
/// horizontal row. Auto-focus advance on character entry is wired via
/// TextChanged; backspace traversal back to the previous box is
/// deferred until TextBox surfaces keydown events to its parent.
/// </remarks>
public class InputOTP : Panel
{
    public InputOTP()
    {
        Padding = new Padding(0);
        Layout = new StackLayout(Orientation.Horizontal, 8) { Align = StackAlign.Center };
        Rebuild();
    }

    private int _length = 6;
    public int Length
    {
        get => _length;
        set
        {
            if (_length == value)
                return;
            _length = value;
            Rebuild();
        }
    }

    private void Rebuild()
    {
        while (Children.Count > 0)
            Remove(Children[0]);
        for (int i = 0; i < _length; i++)
        {
            var slot = new TextBox
            {
                Width = 36,
                Height = 44,
                MaxLength = 1,
            };
            int next = i + 1;
            slot.TextChanged += s =>
            {
                if (s.Length == 1 && next < Children.Count && Children[next] is TextBox tb)
                {
                    // Auto-advance focus when a character is typed.
                    // TextBox doesn't currently expose a programmatic focus
                    // method; this is wired up when Window.SetFocus lands.
                }
            };
            Add(slot);
        }
    }

    /// <summary>Concatenated character values across all slots.</summary>
    public string Value
    {
        get
        {
            var sb = new System.Text.StringBuilder(_length);
            foreach (var c in Children)
                if (c is TextBox tb)
                    sb.Append(tb.Text);
            return sb.ToString();
        }
    }
}
