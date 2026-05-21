namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Text-only time entry — mirrors the web template's
/// <c>&lt;TimePicker&gt;</c>. Thin <see cref="TextBox"/> subclass with
/// HH:mm placeholder + parsing. A clock-face popup is deferred to a
/// future control-coverage pass.
/// </summary>
public class TimePicker : TextBox
{
    public TimePicker()
    {
        Placeholder = "HH:mm";
        Width = 80;
    }

    public System.TimeOnly? Value
    {
        get => System.TimeOnly.TryParse(Text, out var t) ? t : null;
        set => Text = value?.ToString("HH:mm") ?? "";
    }
}
