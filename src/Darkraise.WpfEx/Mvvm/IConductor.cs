namespace Darkraise.WpfEx;

/// <summary>
/// Manages child screen lifecycle. Used by <see cref="TabControlAssist"/>
/// to close tabs via <see cref="DeactivateItemAsync"/>.
/// </summary>
public interface IConductor
{
    /// <summary>
    /// Deactivates a child item.
    /// </summary>
    /// <param name="item">The child item to deactivate.</param>
    /// <param name="close">Whether to close (remove) the item.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task DeactivateItemAsync(object item, bool close, CancellationToken cancellationToken = default);
}
