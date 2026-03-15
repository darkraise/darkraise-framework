using System.Windows;
using System.Windows.Controls;

namespace Darkraise.WpfEx;

/// <summary>
/// Attached property for hosting a ViewModel's View inside a <see cref="ContentControl"/>.
/// When set, uses <see cref="ViewLocator"/> to find the View and sets DataContext.
/// Use this for imperative View resolution; prefer DataTemplates for standard scenarios.
/// </summary>
public static class ViewModelPresenter
{
    /// <summary>
    /// Sets the ViewModel whose View should be displayed in the ContentControl.
    /// </summary>
    public static readonly DependencyProperty ModelProperty =
        DependencyProperty.RegisterAttached(
            "Model",
            typeof(object),
            typeof(ViewModelPresenter),
            new PropertyMetadata(null, OnModelChanged));

    /// <summary>
    /// Gets the Model attached property value.
    /// </summary>
    public static object? GetModel(DependencyObject obj) => obj.GetValue(ModelProperty);

    /// <summary>
    /// Sets the Model attached property value.
    /// </summary>
    public static void SetModel(DependencyObject obj, object? value) => obj.SetValue(ModelProperty, value);

    private static void OnModelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ContentControl contentControl)
            return;

        if (e.NewValue is null)
        {
            contentControl.Content = null;
            return;
        }

        var view = ViewLocator.LocateForModel(e.NewValue);
        if (view is FrameworkElement fe)
            fe.DataContext = e.NewValue;

        contentControl.Content = view;
    }
}
