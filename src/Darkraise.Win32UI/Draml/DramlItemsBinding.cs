namespace Darkraise.Win32UI.Draml;

using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Reflection;
using Darkraise.Win32UI.Core;

/// <summary>
/// Observes an <c>ItemsSource</c> binding at two levels: the source property (INPC — the
/// collection instance may be reassigned) and the collection itself
/// (<see cref="INotifyCollectionChanged"/> — contents change). Every change re-applies the
/// whole collection (full rebuild, no diffing), marshaled to the UI thread while the pump runs.
/// </summary>
internal sealed class DramlItemsBinding : IDisposable
{
    private readonly object _source;
    private readonly PropertyInfo _property;
    private readonly Action<IEnumerable?> _applyAll;
    private INotifyCollectionChanged? _observed;
    private bool _disposed;

    public DramlItemsBinding(object source, PropertyInfo property, Action<IEnumerable?> applyAll)
    {
        _source = source;
        _property = property;
        _applyAll = applyAll;

        Attach(_property.GetValue(_source) as IEnumerable);
        if (source is INotifyPropertyChanged inpc)
            inpc.PropertyChanged += OnSourceChanged;
    }

    private void OnSourceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != _property.Name)
            return;
        Marshal(() => Attach(_property.GetValue(_source) as IEnumerable));
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        Marshal(() => _applyAll(_property.GetValue(_source) as IEnumerable));

    private void Attach(IEnumerable? collection)
    {
        if (_observed is not null)
            _observed.CollectionChanged -= OnCollectionChanged;
        _observed = collection as INotifyCollectionChanged;
        if (_observed is not null)
            _observed.CollectionChanged += OnCollectionChanged;
        _applyAll(collection);
    }

    private void Marshal(Action action)
    {
        if (!MessageLoop.IsRunning || MessageLoop.CheckAccess())
        {
            if (!_disposed)
                action();
        }
        else
        {
            MessageLoop.BeginInvoke(() =>
            {
                if (!_disposed)
                    action();
            });
        }
    }

    public void Dispose()
    {
        _disposed = true;
        if (_source is INotifyPropertyChanged inpc)
            inpc.PropertyChanged -= OnSourceChanged;
        if (_observed is not null)
            _observed.CollectionChanged -= OnCollectionChanged;
    }
}
