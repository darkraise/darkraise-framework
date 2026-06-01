namespace Darkraise.WpfEx.MaterialDesign.ViewModels;

/// <summary>
/// Represents the result of a dialog.
/// </summary>
public enum DialogResult
{
    /// <summary>
    /// User clicked OK.
    /// </summary>
    OK,

    /// <summary>
    /// User clicked Cancel or closed the dialog.
    /// </summary>
    Cancel,

    /// <summary>
    /// User clicked the additional button.
    /// </summary>
    Additional,
}
