using MaterialDesignThemes.Wpf;

namespace Darkraise.WpfEx.MaterialDesign.Extensions;

/// <summary>
/// Options for configuring dialog appearance.
/// </summary>
public class DialogOptions
{
    /// <summary>
    /// Gets or sets the dialog title.
    /// </summary>
    public string Title { get; set; } = "Dialog";

    /// <summary>
    /// Gets or sets the dialog message.
    /// </summary>
    public string? Message { get; set; }

    /// <summary>
    /// Gets or sets the OK button content.
    /// </summary>
    public string OkButtonContent { get; set; } = "OK";

    /// <summary>
    /// Gets or sets the Cancel button content.
    /// </summary>
    public string CancelButtonContent { get; set; } = "Cancel";

    /// <summary>
    /// Gets or sets the Additional button content.
    /// </summary>
    public string? AdditionalButtonContent { get; set; }

    /// <summary>
    /// Gets or sets whether to show the OK button.
    /// </summary>
    public bool ShowOkButton { get; set; } = true;

    /// <summary>
    /// Gets or sets whether to show the Cancel button.
    /// </summary>
    public bool ShowCancelButton { get; set; } = true;

    /// <summary>
    /// Gets or sets whether to show the Additional button.
    /// </summary>
    public bool ShowAdditionalButton { get; set; }

    /// <summary>
    /// Gets or sets whether to show the icon.
    /// </summary>
    public bool ShowIcon { get; set; } = false;

    /// <summary>
    /// Gets or sets the icon kind.
    /// </summary>
    public PackIconKind? IconKind { get; set; }

    /// <summary>
    /// Gets or sets whether to hide the dialog owner.
    /// </summary>
    public bool HideDialogOwner { get; set; } = false;
}
