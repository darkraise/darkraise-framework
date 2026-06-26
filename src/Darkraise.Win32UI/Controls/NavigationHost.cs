namespace Darkraise.Win32UI.Controls;

using System.Collections.Specialized;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Mvvm;

/// <summary>
/// Renders the active screen of a bound <see cref="OneActiveConductor{T}"/> (or an imperative control),
/// swapping the single child on navigation. Caches each screen's view and DETACHES it on swap (preserving
/// view state), disposing + cleaning up only when a screen leaves the conductor. Win32UI's ContentControl.
/// </summary>
public class NavigationHost : ContainerControl
{
    private readonly Dictionary<DarkraiseScreen, (Control Root, IView? View)> _cache = [];
    private OneActiveConductor<DarkraiseScreen>? _conductor;
    private Control? _current;

    public Control? Current => _current;

    public void Bind(OneActiveConductor<DarkraiseScreen> conductor)
    {
        ArgumentNullException.ThrowIfNull(conductor);
        if (ReferenceEquals(_conductor, conductor))
            return;

        if (_conductor is not null)
        {
            _conductor.PropertyChanged -= OnConductorPropertyChanged;
            _conductor.Items.CollectionChanged -= OnItemsChanged;
        }
        _conductor = conductor;
        _conductor.PropertyChanged += OnConductorPropertyChanged;
        _conductor.Items.CollectionChanged += OnItemsChanged;
        ShowActive();
    }

    /// <summary>Imperative (non-conductor) content; swaps and disposes the previous like a normal child.</summary>
    public void SetContent(Control? content)
    {
        if (ReferenceEquals(_current, content))
            return;
        if (_current is not null)
            Remove(_current);
        _current = content;
        if (content is not null)
            Add(content);
    }

    private void OnConductorPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(OneActiveConductor<DarkraiseScreen>.ActiveItem))
            ShowActive();
    }

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is null)
            return;
        foreach (DarkraiseScreen removed in e.OldItems)
        {
            if (!_cache.TryGetValue(removed, out var entry))
                continue;
            _cache.Remove(removed);
            entry.View?.OnCleanup();
            if (ReferenceEquals(_current, entry.Root))
            {
                Detach(entry.Root);
                _current = null;
            }
            entry.Root.Dispose();
        }
    }

    private void ShowActive()
    {
        var active = _conductor?.ActiveItem;
        var next = active is null ? null : ResolveView(active);

        if (ReferenceEquals(_current, next))
            return;

        if (_current is not null)
            Detach(_current);

        _current = next;
        if (next is not null)
            Add(next);
    }

    // CreateViewWithInstance is [RequiresUnreferencedCode]; this is the single reflection boundary of the
    // MVVM view path. Suppress IL2026 here so the warning doesn't propagate up through event-driven callers.
    // Win32UI is IsAotCompatible, so this suppression is required or the build fails the AOT gate.
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage(
        "Trimming",
        "IL2026",
        Justification = "MVVM view resolution uses reflection by design; consumers opt in via [RootViewModel]/DataTemplateBinder."
    )]
    private Control? ResolveView(DarkraiseScreen screen)
    {
        if (_cache.TryGetValue(screen, out var cached))
            return cached.Root;

        var (root, view) = DataTemplateBinder.CreateViewWithInstance(screen);
        if (root is null)
            return null;
        _cache[screen] = (root, view as IView);
        return root;
    }

    protected override void OnDisposing()
    {
        if (_conductor is not null)
        {
            _conductor.PropertyChanged -= OnConductorPropertyChanged;
            _conductor.Items.CollectionChanged -= OnItemsChanged;
        }
        foreach (var entry in _cache.Values)
            entry.View?.OnCleanup();
        _cache.Clear();
        base.OnDisposing();
    }
}
