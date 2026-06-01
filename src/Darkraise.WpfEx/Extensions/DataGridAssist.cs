using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Darkraise.WpfEx.Extensions;

/// <summary>
/// Attached properties for DataGrid theme integration.
/// Automatically applies themed styles to DataGridTextColumn, DataGridCheckBoxColumn,
/// and DataGridComboBoxColumn elements, which otherwise use hardcoded defaults
/// without BasedOn. Also enables single-click editing for CheckBox columns.
/// </summary>
public static class DataGridAssist
{
    private const string CheckBoxStyleKey = "Darkraise.Style.DataGrid.CheckBox";
    private const string CheckBoxEditingStyleKey = "Darkraise.Style.DataGrid.CheckBox.Editing";
    private const string ComboBoxDisplayStyleKey = "Darkraise.Style.DataGrid.ComboBox.Display";
    private const string ComboBoxEditingStyleKey = "Darkraise.Style.DataGrid.ComboBox";
    private const string TextBoxEditingStyleKey = "Darkraise.Style.DataGrid.TextBox";

    public static bool GetApplyTheme(DependencyObject obj) => (bool)obj.GetValue(ApplyThemeProperty);

    public static void SetApplyTheme(DependencyObject obj, bool value) => obj.SetValue(ApplyThemeProperty, value);

    public static readonly DependencyProperty ApplyThemeProperty = DependencyProperty.RegisterAttached(
        "ApplyTheme",
        typeof(bool),
        typeof(DataGridAssist),
        new PropertyMetadata(false, OnApplyThemeChanged)
    );

    private static void OnApplyThemeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DataGrid dataGrid)
            return;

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
        if (sender is not DataGrid { IsReadOnly: false } dataGrid)
            return;
        if (e.OriginalSource is not DependencyObject source)
            return;

        var cell = FindAncestor<DataGridCell>(source);
        if (cell is null || cell.IsEditing || cell.IsReadOnly)
            return;
        if (cell.Column is not DataGridCheckBoxColumn)
            return;

        cell.Focus();
        dataGrid.BeginEdit(e);
    }

    private static void ApplyColumnStyles(DataGrid dataGrid)
    {
        var cbElementStyle = dataGrid.TryFindResource(CheckBoxStyleKey) as Style;
        var cbEditingStyle = dataGrid.TryFindResource(CheckBoxEditingStyleKey) as Style;
        var comboDisplayStyle = dataGrid.TryFindResource(ComboBoxDisplayStyleKey) as Style;
        var comboEditingStyle = dataGrid.TryFindResource(ComboBoxEditingStyleKey) as Style;
        var textEditingStyle = dataGrid.TryFindResource(TextBoxEditingStyleKey) as Style;

        foreach (var column in dataGrid.Columns)
        {
            switch (column)
            {
                // Only apply if the user hasn't explicitly set a style on the column
                case DataGridCheckBoxColumn cbCol:
                    if (
                        cbElementStyle is not null
                        && cbCol.ReadLocalValue(DataGridCheckBoxColumn.ElementStyleProperty) == DependencyProperty.UnsetValue
                    )
                        cbCol.ElementStyle = cbElementStyle;
                    if (
                        cbEditingStyle is not null
                        && cbCol.ReadLocalValue(DataGridCheckBoxColumn.EditingElementStyleProperty)
                            == DependencyProperty.UnsetValue
                    )
                        cbCol.EditingElementStyle = cbEditingStyle;
                    break;

                case DataGridComboBoxColumn comboCol:
                    if (
                        comboDisplayStyle is not null
                        && comboCol.ReadLocalValue(DataGridComboBoxColumn.ElementStyleProperty) == DependencyProperty.UnsetValue
                    )
                        comboCol.ElementStyle = comboDisplayStyle;
                    if (
                        comboEditingStyle is not null
                        && comboCol.ReadLocalValue(DataGridComboBoxColumn.EditingElementStyleProperty)
                            == DependencyProperty.UnsetValue
                    )
                        comboCol.EditingElementStyle = comboEditingStyle;
                    break;

                case DataGridTextColumn textCol:
                    if (
                        textEditingStyle is not null
                        && textCol.ReadLocalValue(DataGridBoundColumn.EditingElementStyleProperty)
                            == DependencyProperty.UnsetValue
                    )
                        textCol.EditingElementStyle = textEditingStyle;
                    break;
            }
        }
    }

    private static T? FindAncestor<T>(DependencyObject? d)
        where T : DependencyObject
    {
        while (d is not null)
        {
            if (d is T match)
                return match;
            d = VisualTreeHelper.GetParent(d);
        }
        return null;
    }
}
