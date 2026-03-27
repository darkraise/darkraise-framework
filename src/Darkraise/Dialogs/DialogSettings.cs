namespace Darkraise.Dialogs;

/// <summary>
/// Settings for configuring dialog appearance and behavior.
/// </summary>
public class DialogSettings
{
    /// <summary>
    /// Gets or sets the dialog title.
    /// </summary>
    public string? Title { get; set; }

    /// <summary>
    /// Gets or sets the OK button content.
    /// </summary>
    public string OkButtonContent { get; set; } = "OK";

    /// <summary>
    /// Gets or sets the Cancel button content.
    /// </summary>
    public string CancelButtonContent { get; set; } = "Cancel";

    /// <summary>
    /// Gets or sets optional window property overrides (Width, Height, etc.).
    /// </summary>
    public IDictionary<string, object>? WindowSettings { get; set; }
}
