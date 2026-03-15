using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Darkraise.WpfEx.Extensions;

/// <summary>
/// Attached properties for DataGrid theme integration.
/// Automatically applies themed styles to DataGridCheckBoxColumn elements,
/// which otherwise use a hardcoded default ElementStyle without BasedOn.
/// Also enables single-click editing for CheckBox columns.
/// </summary>
public static class DataGridAssist
{
    private const string CheckBoxStyleKey = "Darkraise.Style.DataGrid.CheckBox";
    private const string CheckBoxEditingStyleKey = "Darkraise.Style.DataGrid.CheckBox.Editing";

    public static bool GetApplyTheme(DependencyObject obj) => (bool)obj.GetValue(ApplyThemeProperty);
    public static void SetApplyTheme(DependencyObject obj, bool value) => obj.SetValue(ApplyThemeProperty, value);

    public static readonly DependencyProperty ApplyThemeProperty = DependencyProperty.RegisterAttached(
        "ApplyTheme",
        typeof(bool),
        typeof(DataGridAssist),
        new PropertyMetadata(false, OnApplyThemeChanged));

    private static void OnApplyThemeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DataGrid dataGrid) return;

        if ((bool)e.NewValue)
        {
            dataGrid.Loaded += OnDataGridLoaded;
            dataGrid.PreviewMouseLeftButtonDown += OnCheckBoxColumnClick;
            if (dataGrid.IsLoaded)
                ApplyColumnStyles(dataGrid);
        }
        else
        {
            dataGrid.Loaded -= OnDataGridLoaded;
            dataGrid.PreviewMouseLeftButtonDown -= OnCheckBoxColumnClick;
        }
    }

    private static void OnDataGridLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is DataGrid dataGrid)
            ApplyColumnStyles(dataGrid);
    }

    /// <summary>
    /// Enables single-click editing for DataGridCheckBoxColumn cells.
    /// Without this, WPF requires double-click to enter edit mode before the checkbox can be toggled.
    /// </summary>
    private static void OnCheckBoxColumnClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not DataGrid { IsReadOnly: false } dataGrid) return;
        if (e.OriginalSource is not DependencyObject source) return;

        var cell = FindAncestor<DataGridCell>(source);
        if (cell is null || cell.IsEditing || cell.IsReadOnly) return;
        if (cell.Column is not DataGridCheckBoxColumn) return;

        cell.Focus();
        dataGrid.BeginEdit(e);
    }

    private static void ApplyColumnStyles(DataGrid dataGrid)
    {
        var elementStyle = dataGrid.TryFindResource(CheckBoxStyleKey) as Style;
        var editingStyle = dataGrid.TryFindResource(CheckBoxEditingStyleKey) as Style;

        if (elementStyle is null && editingStyle is null) return;

        foreach (var column in dataGrid.Columns)
        {
            if (column is not DataGridCheckBoxColumn cbCol) continue;

            // Only apply if the user hasn't explicitly set a style on the column
            if (elementStyle is not null &&
                cbCol.ReadLocalValue(DataGridCheckBoxColumn.ElementStyleProperty) == DependencyProperty.UnsetValue)
                cbCol.ElementStyle = elementStyle;

            if (editingStyle is not null &&
                cbCol.ReadLocalValue(DataGridCheckBoxColumn.EditingElementStyleProperty) == DependencyProperty.UnsetValue)
                cbCol.EditingElementStyle = editingStyle;
        }
    }

    private static T? FindAncestor<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d is not null)
        {
            if (d is T match) return match;
            d = VisualTreeHelper.GetParent(d);
        }
        return null;
    }
}
