namespace Darkraise.Win32UI.Tests.Showcase;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIShowcase.Settings.ViewModels;
using Darkraise.Win32UIShowcase.Settings.Views;

/// <summary>
/// Stage 1 fix round: the Settings view's teardown. In the OpenScreen hosting idiom the view's
/// only teardown signal is the content tree's disposal (what <c>Window.DisposeContentTree</c>
/// runs on close), so these pin that disposing the tree deterministically stops the scroll
/// animation and deactivates the screen. HWND-free.
/// </summary>
[Collection("ThemeManager")]
public class ShowcaseSettingsViewTests
{
    public ShowcaseSettingsViewTests()
    {
        ThemeManager.Initialize();
        ThemeManager.SetMode(ThemeMode.Dark);
        ThemeManager.SetAccent(AccentPreset.Default);
    }

    private static (SettingsViewModel Vm, SettingsView View) BuildView()
    {
        var vm = new SettingsViewModel();
        var view = new SettingsView();
        view.Initialize(vm);
        return (vm, view);
    }

    // Mirrors Window.DisposeContentTree: every child tree disposed, then the root itself.
    private static void DisposeTreeLikeWindowClose(Control root)
    {
        if (root is ContainerControl container)
            container.DisposeChildren();
        root.Dispose();
    }

    [Fact]
    public async Task TreeDisposal_DeactivatesTheScreen_DetachingItsThemeHook()
    {
        var (vm, view) = BuildView();
        await vm.ActivateAsync();

        DisposeTreeLikeWindowClose(view.Root);

        Assert.False(vm.IsActive);
        ThemeManager.SetMode(ThemeMode.Light);
        Assert.Equal(ThemeMode.Dark, vm.ThemeMode);
    }

    [Fact]
    public void TreeDisposal_DisposesTheScrollAnimationTimer()
    {
        var (_, view) = BuildView();
        view.StartScrollAnimationForTests(400);
        Assert.True(view.HasScrollAnimationForTests);

        DisposeTreeLikeWindowClose(view.Root);

        Assert.False(view.HasScrollAnimationForTests);
    }
}
