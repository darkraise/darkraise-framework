using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo.ViewModels;

namespace Darkraise.Win32UIDemo.Views;

public class ComponentPageView : ViewBase<ComponentPageViewModel>
{
    protected override Control BuildView(ComponentPageViewModel vm) =>
        vm.Body ?? new Label { Text = "No content for " + vm.DisplayName };
}
