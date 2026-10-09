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
/// Buttons to display on a themed dialog (<c>WindowDialog</c>, <c>ModalDialog</c>).
/// <para>Not to be confused with <c>Darkraise.Win32UI.Automation.Dialog.DialogButtons</c>, which drives the
/// native MessageBox: that one carries Retry/Abort/Ignore members these dialogs cannot render, and
/// pairs with its own DialogResult. Keep the two separate rather than merging them.</para>
/// </summary>
public enum DialogButtons
{
    OK,
    OKCancel,
    YesNo,
    YesNoCancel,
}
