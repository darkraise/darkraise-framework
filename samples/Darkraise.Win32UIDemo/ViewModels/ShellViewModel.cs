using Darkraise.Mvvm;
using Darkraise.Mvvm.Attributes;

namespace Darkraise.Win32UIDemo.ViewModels;

[RootViewModel]
public class ShellViewModel : OneActiveConductor<DarkraiseScreen>
{
    public string Title => "Darkraise Win32UI Demo";

    public List<(string Name, Func<DarkraiseScreen> Factory)> Pages { get; } = [];

    protected override Task OnInitializedAsync(CancellationToken cancellationToken)
    {
        DisplayName = Title;

        Pages.AddRange([
            ("Theming", () => Resolve<ThemingViewModel>()),
            ("Typography", () => Resolve<TypographyViewModel>()),
            ("Buttons", () => Resolve<ButtonsViewModel>()),
            ("Inputs", () => Resolve<InputsViewModel>()),
            ("Selection", () => Resolve<SelectionViewModel>()),
            ("Data", () => Resolve<DataViewModel>()),
            ("Navigation", () => Resolve<NavigationViewModel>()),
            ("Tabs", () => Resolve<TabsViewModel>()),
            ("Icons", () => Resolve<IconsViewModel>()),
            ("Animation", () => Resolve<AnimationViewModel>()),
            ("Dialogs", () => Resolve<DialogsViewModel>()),
            ("Popover", () => Resolve<PopoverViewModel>()),
            ("Cards", () => Resolve<CardsViewModel>()),
            ("ScrollViewer", () => Resolve<ScrollViewerDemoViewModel>()),
            ("Misc", () => Resolve<MiscViewModel>()),
        ]);

        return ActivateItemAsync(Pages[0].Factory());
    }

    public Task NavigateTo(int index)
    {
        if (index < 0 || index >= Pages.Count) return Task.CompletedTask;
        return ActivateItemAsync(Pages[index].Factory());
    }
}
