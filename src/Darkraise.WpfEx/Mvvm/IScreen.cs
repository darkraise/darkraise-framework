using System.ComponentModel;

namespace Darkraise.WpfEx;

/// <summary>
/// Defines the lifecycle contract for a screen ViewModel.
/// </summary>
public interface IScreen : INotifyPropertyChanged
{
    /// <summary>
    /// Gets or sets the display name (used as window title).
    /// </summary>
    string DisplayName { get; set; }

    /// <summary>
    /// Gets whether this screen has been initialized.
    /// </summary>
    bool IsInitialized { get; }

    /// <summary>
    /// Gets whether this screen is currently active.
    /// </summary>
    bool IsActive { get; }

    /// <summary>
    /// Activates this screen. Calls <c>OnInitializedAsync</c> on first activation,
    /// then <c>OnActivatedAsync</c> on every activation.
    /// </summary>
    Task ActivateAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Deactivates this screen.
    /// </summary>
    /// <param name="close">Whether to close (dispose) the screen.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task DeactivateAsync(bool close, CancellationToken cancellationToken = default);

    /// <summary>
    /// Requests closing this screen.
    /// </summary>
    /// <param name="dialogResult">Optional dialog result for dialog windows.</param>
    Task TryCloseAsync(bool? dialogResult = null);
}
