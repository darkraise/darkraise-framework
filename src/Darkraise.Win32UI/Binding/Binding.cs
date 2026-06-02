namespace Darkraise.Win32UI.Binding;

using System.ComponentModel;
using System.Linq.Expressions;
using System.Reflection;
using Darkraise.Win32UI.Core;

public enum BindingMode
{
    OneWay,
    TwoWay,
}

/// <summary>
/// Represents a live binding between a source property and a target action.
/// Uses PropertyInfo.GetValue/SetValue for NativeAOT safety.
/// </summary>
public sealed class Binding<TSource, TProp> : IDisposable
    where TSource : INotifyPropertyChanged
{
    private readonly TSource _source;
    private readonly PropertyInfo _propertyInfo;
    private readonly string _propertyName;
    private readonly Action<TProp> _applyToTarget;
    private readonly bool _twoWay;
    private bool _isUpdating;

    public Binding(
        TSource source,
        Expression<Func<TSource, TProp>> sourceExpression,
        Action<TProp> applyToTarget,
        Action<TProp>? applyToSource = null,
        BindingMode mode = BindingMode.OneWay
    )
    {
        _source = source;
        _propertyInfo = BindingEngine.GetPropertyInfo(sourceExpression);
        _propertyName = _propertyInfo.Name;
        _applyToTarget = applyToTarget;
        _twoWay = mode == BindingMode.TwoWay;
        _ = applyToSource; // Source writes go through reflection in UpdateSource; the delegate is retained only for API compatibility.

        _source.PropertyChanged += OnSourceChanged;

        // Initial sync
        PushToTarget();
    }

    private void OnSourceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != _propertyName || _isUpdating)
            return;

        if (!MessageLoop.IsInitialized || MessageLoop.CheckAccess())
            PushToTarget();
        else
            MessageLoop.BeginInvoke(PushToTarget);
    }

    private void PushToTarget()
    {
        _isUpdating = true;
        try
        {
            var value = (TProp)_propertyInfo.GetValue(_source)!;
            _applyToTarget(value);
        }
        finally
        {
            _isUpdating = false;
        }
    }

    /// <summary>
    /// Called by the target control when its value changes (for two-way binding).
    /// </summary>
    public void UpdateSource(TProp value)
    {
        if (_isUpdating || !_twoWay)
            return;
        _isUpdating = true;
        try
        {
            _propertyInfo.SetValue(_source, value);
        }
        finally
        {
            _isUpdating = false;
        }
    }

    public void Dispose()
    {
        _source.PropertyChanged -= OnSourceChanged;
    }
}
