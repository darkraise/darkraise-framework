namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Password entry with masked characters — thin wrapper around
/// <see cref="TextBox"/> that flips <see cref="TextBox.IsPassword"/> on
/// by default. Mirrors the web template's <c>&lt;PasswordInput&gt;</c>.
/// </summary>
/// <remarks>
/// The web spec includes a visibility toggle button (eye icon to
/// temporarily reveal the password). That involves a composite layout
/// (text input + toggle button + state on the button); for now the toggle
/// is deferred and PasswordInput is pure-masked.
/// </remarks>
public class PasswordInput : TextBox
{
    public PasswordInput()
    {
        IsPassword = true;
    }
}
