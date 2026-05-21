namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Text-only date entry — mirrors the web template's
/// <c>&lt;DateInput&gt;</c>. Thin <see cref="TextBox"/> subclass with a
/// date placeholder and parsing helpers. Complementary to
/// <see cref="DatePicker"/> which opens a calendar popup.
/// </summary>
public class DateInput : TextBox
{
    public DateInput()
    {
        Placeholder = "yyyy-MM-dd";
    }

    /// <summary>Parsed date or null when Text is empty / invalid.</summary>
    public System.DateOnly? Value
    {
        get => System.DateOnly.TryParse(Text, out var d) ? d : null;
        set => Text = value?.ToString("yyyy-MM-dd") ?? "";
    }
}
