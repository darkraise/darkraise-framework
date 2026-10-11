namespace Darkraise.Win32UI.Tests.Generators;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using StackPanel = Darkraise.Win32UI.Controls.LayoutPrimitives.StackPanel;

[Collection("ThemeManager")]
public class CompiledBindingTests
{
    public CompiledBindingTests() => ThemeManager.Initialize();

    private static (CompiledLoginViewModel Vm, StackPanel Root) Arrange()
    {
        var vm = new CompiledLoginViewModel { UserName = "alice" };
        var view = new CompiledLoginView();
        view.Initialize(vm);
        return (vm, (StackPanel)view.Root);
    }

    [Fact]
    public void CompiledView_Builds_AndPushesInitialValues()
    {
        var (_, root) = Arrange();
        Assert.Equal("alice", ((Label)root.Children[0]).Text);
    }

    [Fact]
    public void CompiledBinding_OneWay_FollowsPropertyChanged()
    {
        var (vm, root) = Arrange();
        vm.UserName = "bob";
        Assert.Equal("bob", ((Label)root.Children[0]).Text);
    }

    [Fact]
    public void CompiledBinding_TwoWay_WritesBack()
    {
        var (vm, root) = Arrange();
        ((CheckBox)root.Children[2]).IsChecked = true;
        Assert.True(vm.Remember);
    }

    [Fact]
    public void CompiledCommand_Click_ExecutesWithLiveParameter()
    {
        var (vm, root) = Arrange();
        vm.UserName = "bob"; // mutate after Initialize: an eager capture would still deliver "alice"
        ((Button)root.Children[3]).OnClick();
        Assert.Equal("bob", vm.Received);
    }

    [Fact]
    public void CompiledCommand_CanExecuteFalse_DisablesButtonUpFront()
    {
        var vm = new CompiledLoginViewModel { UserName = "alice", CanSignIn = false };
        var view = new CompiledLoginView();
        view.Initialize(vm);
        var root = (StackPanel)view.Root;

        Assert.False(((Button)root.Children[3]).Enabled);
    }
}
