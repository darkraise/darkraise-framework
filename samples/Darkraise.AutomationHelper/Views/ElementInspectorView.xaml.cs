using System.Windows.Controls;
using Darkraise.AutomationHelper.Models;
using Darkraise.AutomationHelper.ViewModels;

namespace Darkraise.AutomationHelper.Views;

public partial class ElementInspectorView : UserControl
{
    public ElementInspectorView()
    {
        InitializeComponent();
    }

    void TreeView_SelectedItemChanged(object sender, System.Windows.RoutedPropertyChangedEventArgs<object> e)
    {
        if (DataContext is ElementInspectorViewModel vm && e.NewValue is ElementTreeItem item)
        {
            vm.SelectedElement = item;
        }
    }
}
