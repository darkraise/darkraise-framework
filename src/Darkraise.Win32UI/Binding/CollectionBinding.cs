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
        // The visual tree may only be touched on the UI thread. A background thread raising
        // this event would otherwise mutate children while the pump is laying them out.
        if (Core.MessageLoop.IsRunning && !Core.MessageLoop.CheckAccess())
        {
            Core.MessageLoop.BeginInvoke(() => ApplyChange(e));
            return;
        }

        ApplyChange(e);
    }

    private void ApplyChange(NotifyCollectionChangedEventArgs e)
    {
        switch (e.Action)
        {
            case NotifyCollectionChangedAction.Add when e.NewStartingIndex >= 0:
                InsertRange(e.NewStartingIndex, e.NewItems!);
                break;

            case NotifyCollectionChangedAction.Remove when e.OldStartingIndex >= 0:
                RemoveRange(e.OldStartingIndex, e.OldItems!.Count);
                break;

            case NotifyCollectionChangedAction.Replace when e.NewStartingIndex >= 0:
                RemoveRange(e.NewStartingIndex, e.OldItems!.Count);
                InsertRange(e.NewStartingIndex, e.NewItems!);
                break;

            case NotifyCollectionChangedAction.Move when e.OldStartingIndex >= 0 && e.NewStartingIndex >= 0:
                RemoveRange(e.OldStartingIndex, e.OldItems!.Count);
                InsertRange(e.NewStartingIndex, e.NewItems!);
                break;

            default:
                // Reset, or a change that carries no usable index. Any partial handling here
                // would desynchronize child indices from source indices, so rebuild.
                Rebuild();
                break;
        }
    }

    private void InsertRange(int index, System.Collections.IList items)
    {
        for (var i = 0; i < items.Count; i++)
            _target.Insert(index + i, _template((T)items[i]!));
    }

    private void RemoveRange(int index, int count)
    {
        for (var i = count - 1; i >= 0; i--)
        {
            var idx = index + i;
            if (idx >= 0 && idx < _target.Children.Count)
                _target.Remove(_target.Children[idx]);
        }
    }

    private void Rebuild()
    {
        while (_target.Children.Count > 0)
            _target.Remove(_target.Children[^1]);

        foreach (var item in _source)
            _target.Add(_template(item));
    }

    public void Dispose()
    {
        _source.CollectionChanged -= OnCollectionChanged;
    }
}
