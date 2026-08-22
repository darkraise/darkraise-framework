using System.Collections.ObjectModel;
using Darkraise.Logging;

namespace Darkraise.Mvvm;

/// <summary>
/// A conductor that maintains a collection of child screens with one active at a time.
/// Used for tab-based navigation where switching tabs deactivates the previous
/// and activates the new one.
/// </summary>
/// <typeparam name="T">The type of child screens.</typeparam>
public abstract class OneActiveConductor<T> : DarkraiseScreen, IConductor
    where T : DarkraiseScreen
{
    private T? _activeItem;

    /// <summary>
    /// Gets the collection of child items.
    /// </summary>
    public ObservableCollection<T> Items { get; } = [];

    /// <summary>
    /// Gets or sets the currently active item. Setting this activates the item;
    /// setting <see langword="null"/> deactivates the current one.
    /// </summary>
    public T? ActiveItem
    {
        get => _activeItem;
        set
        {
            if (ReferenceEquals(_activeItem, value))
                return;

            if (value is null)
            {
                var previous = _activeItem;
                _activeItem = null;
                OnPropertyChanged(nameof(ActiveItem));

                if (previous is not null)
                    _ = DeactivateItemSafeAsync(previous, close: false);
                return;
            }

            // A setter cannot be awaited; run activation on the background and log
            // any fault instead of losing it.
            _ = ActivateItemSafeAsync(value);
        }
    }

    private async Task ActivateItemSafeAsync(T item)
    {
        try
        {
            await ActivateItemAsync(item);
        }
        catch (Exception ex)
        {
            Logger.Error("ActiveItem activation failed", ex);
        }
    }

    private async Task DeactivateItemSafeAsync(T item, bool close)
    {
        try
        {
            await DeactivateItemAsync(item, close);
        }
        catch (Exception ex)
        {
            Logger.Error("ActiveItem deactivation failed", ex);
        }
    }

    /// <summary>
    /// Activates a child item, deactivating the previously active one.
    /// Adds the item to <see cref="Items"/> if not already present.
    /// </summary>
    public async Task ActivateItemAsync(T item, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (ReferenceEquals(_activeItem, item))
            return;

        if (!Items.Contains(item))
            Items.Add(item);

        var previous = _activeItem;
        _activeItem = item;
        OnPropertyChanged(nameof(ActiveItem));

        if (previous is not null && !ReferenceEquals(previous, item))
            await previous.DeactivateAsync(close: false, cancellationToken);

        if (IsActive)
            await item.ActivateAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task DeactivateItemAsync(object item, bool close, CancellationToken cancellationToken = default)
    {
        if (item is not T screen)
            return;

        await screen.DeactivateAsync(close, cancellationToken);

        if (!close)
            return;

        Items.Remove(screen);

        if (!ReferenceEquals(_activeItem, screen))
            return;

        var next = Items.Count > 0 ? Items[0] : null;
        _activeItem = next;
        OnPropertyChanged(nameof(ActiveItem));

        if (next is not null && IsActive)
            await next.ActivateAsync(cancellationToken);
    }

    /// <inheritdoc />
    protected override async Task OnActivatedAsync(CancellationToken cancellationToken)
    {
        if (_activeItem is not null)
            await _activeItem.ActivateAsync(cancellationToken);
    }

    /// <inheritdoc />
    protected override async Task OnDeactivatedAsync(bool close, CancellationToken cancellationToken)
    {
        foreach (var item in Items.ToList())
            await item.DeactivateAsync(close, cancellationToken);
    }
}
