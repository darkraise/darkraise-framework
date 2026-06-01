using System.Collections.ObjectModel;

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
    /// Gets or sets the currently active item. Setting this activates the item.
    /// </summary>
    public T? ActiveItem
    {
        get => _activeItem;
        set
        {
            if (!ReferenceEquals(_activeItem, value) && value is not null)
                ActivateItemAsync(value)
                    .ContinueWith(
                        t =>
                            System.Diagnostics.Debug.WriteLine(
                                $"ActiveItem activation failed: {t.Exception?.GetBaseException()}"
                            ),
                        System.Threading.CancellationToken.None,
                        System.Threading.Tasks.TaskContinuationOptions.OnlyOnFaulted,
                        System.Threading.Tasks.TaskScheduler.Default
                    );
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
