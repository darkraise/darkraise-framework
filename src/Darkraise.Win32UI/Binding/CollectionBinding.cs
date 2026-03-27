namespace Darkraise.Win32UI.Binding;

using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Darkraise.Win32UI.Controls;

/// <summary>
/// Binds an ObservableCollection to a ContainerControl, creating child controls via a template function.
/// </summary>
public sealed class CollectionBinding<T> : IDisposable
{
    private readonly ObservableCollection<T> _source;
    private readonly ContainerControl _target;
    private readonly Func<T, Control> _template;

    public CollectionBinding(ObservableCollection<T> source, ContainerControl target, Func<T, Control> template)
    {
        _source = source;
        _target = target;
        _template = template;

        _source.CollectionChanged += OnCollectionChanged;

        // Initial population
        foreach (var item in _source)
            _target.Add(_template(item));
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        switch (e.Action)
        {
            case NotifyCollectionChangedAction.Add:
                foreach (T item in e.NewItems!)
                    _target.Add(_template(item));
                break;
            case NotifyCollectionChangedAction.Remove:
                if (e.OldStartingIndex >= 0)
                {
                    for (int i = e.OldItems!.Count - 1; i >= 0; i--)
                    {
                        var idx = e.OldStartingIndex + i;
                        if (idx < _target.Children.Count)
                            _target.Remove(_target.Children[idx]);
                    }
                }
                break;
            case NotifyCollectionChangedAction.Reset:
                while (_target.Children.Count > 0)
                    _target.Remove(_target.Children[^1]);
                foreach (var item in _source)
                    _target.Add(_template(item));
                break;
        }
    }

    public void Dispose()
    {
        _source.CollectionChanged -= OnCollectionChanged;
    }
}
