namespace Darkraise.Win32UI.Draml;

using System.ComponentModel;
using System.Reflection;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;

/// <summary>
/// String-path DataContext binding created for <c>{Bind Prop}</c>: pushes the source property
/// into the control (marshaled to the UI thread while the pump runs, like
/// <c>Binding&lt;TSource,TProp&gt;</c>) and optionally writes control changes back.
/// </summary>
internal sealed class DramlBinding : IDisposable
{
    private readonly object _source;
    private readonly PropertyInfo _property;
    private readonly Control _target;
    private readonly Action<Control, object?> _applyValue;
    private bool _isUpdating;

    public DramlBinding(object source, PropertyInfo property, Control target, Action<Control, object?> applyValue)
    {
        _source = source;
        _property = property;
        _target = target;
        _applyValue = applyValue;

        PushToTarget();
        if (source is INotifyPropertyChanged inpc)
            inpc.PropertyChanged += OnSourceChanged;
    }

    private void OnSourceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != _property.Name || _isUpdating)
            return;

        if (!MessageLoop.IsRunning || MessageLoop.CheckAccess())
            PushToTarget();
        else
            MessageLoop.BeginInvoke(PushToTarget);
    }

    private void PushToTarget()
    {
        _isUpdating = true;
        try
        {
            _applyValue(_target, _property.GetValue(_source));
        }
        finally
        {
            _isUpdating = false;
        }
    }

    /// <summary>Two-way write-back from a control change subscription.</summary>
    public void WriteBack(object? value)
    {
        if (_isUpdating || !_property.CanWrite)
            return;
        _isUpdating = true;
        try
        {
            _property.SetValue(_source, value);
        }
        finally
        {
            _isUpdating = false;
        }
    }

    public void Dispose()
    {
        if (_source is INotifyPropertyChanged inpc)
            inpc.PropertyChanged -= OnSourceChanged;
    }
}
