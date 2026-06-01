namespace Darkraise.Dialogs;

/// <summary>
/// Result of a dialog interaction.
/// </summary>
public enum DialogResult
{
    None,
    OK,
    Cancel,
    Yes,
    No,
}

/// <summary>
/// Icon type for message dialogs.
/// </summary>
public enum MessageIcon
{
    None,
    Information,
    Warning,
    Error,
    Question,
}

/// <summary>
/// Buttons to display on a dialog.
/// </summary>
public enum DialogButtons
{
    OK,
    OKCancel,
    YesNo,
    YesNoCancel,
}
