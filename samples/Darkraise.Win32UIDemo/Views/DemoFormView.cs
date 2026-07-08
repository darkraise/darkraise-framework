using Darkraise.Win32UI.Binding;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UIDemo.ViewModels;

namespace Darkraise.Win32UIDemo.Views;

public sealed class DemoFormView : ViewBase<DemoFormViewModel>
{
    protected override Control BuildView(DemoFormViewModel vm)
    {
        var greet = View.Button("Greet").Command(vm.GreetCommand).Build();
        greet.Bind(vm, x => x.CanGreet, enabled => greet.Enabled = enabled);

        var reset = View.Button("Reset").Variant(ButtonVariant.Outline).Command(vm.ResetCommand);

        return View.VStack(
                View.Field("Name", View.TextBox().Placeholder("Type a name").Bind(vm, x => x.Name).Width(280), required: true),
                View.CheckBox("Shout the greeting").Bind(vm, x => x.Shout),
                View.HStack(greet, reset).Gap(StackGap.Sm),
                View.Label().Bind(vm, x => x.Greeting).Muted().Wrap()
            )
            .Gap(StackGap.Md)
            .Build();
    }
}
