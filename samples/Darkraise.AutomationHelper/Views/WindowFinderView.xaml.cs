using System.Windows.Controls;
using Darkraise.AutomationHelper.Models;
using Darkraise.AutomationHelper.ViewModels;

namespace Darkraise.AutomationHelper.Views;

public partial class WindowFinderView : UserControl
{
    public WindowFinderView()
    {
        InitializeComponent();
    }

    void TreeView_SelectedItemChanged(object sender, System.Windows.RoutedPropertyChangedEventArgs<object> e)
    {
        if (DataContext is WindowFinderViewModel vm && e.NewValue is WindowTreeItem item)
        {
            vm.SelectedWindow = item;
        }
    }
}
