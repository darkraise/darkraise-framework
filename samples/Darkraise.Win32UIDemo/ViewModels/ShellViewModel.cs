using Darkraise.Mvvm;
using Darkraise.Mvvm.Attributes;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UIDemo.ViewModels;

namespace Darkraise.Win32UIDemo.ViewModels;

[RootViewModel]
public class ShellViewModel : OneActiveConductor<DarkraiseScreen>
{
    public string Title => "Darkraise Win32UI Demo";

    public List<(string Name, IconKind Icon, Func<DarkraiseScreen> Factory)> Pages { get; } = [];

    public ShellViewModel()
    {
        // Populate Pages in the constructor — ShellView.BuildView reads this
        // list before OnInitializedAsync runs, so deferring population to the
        // async init would render an empty sidebar.
        Pages.Add(("Theming", IconKind.Palette, () => Resolve<ThemingViewModel>()));
        Pages.Add(("Typography", IconKind.Type, () => Resolve<TypographyViewModel>()));
        Pages.Add(("Buttons overview", IconKind.MousePointer, () => Resolve<ButtonsViewModel>()));
        Pages.Add(("Inputs overview", IconKind.FormInput, () => Resolve<InputsViewModel>()));
        Pages.Add(("Selection overview", IconKind.ListChecks, () => Resolve<SelectionViewModel>()));
        Pages.Add(("Data overview", IconKind.Database, () => Resolve<DataViewModel>()));
        Pages.Add(("Navigation overview", IconKind.Navigation, () => Resolve<NavigationViewModel>()));
        Pages.Add(("Tabs overview", IconKind.Layers, () => Resolve<TabsViewModel>()));
        Pages.Add(("Icons overview", IconKind.Sparkles, () => Resolve<IconsViewModel>()));
        Pages.Add(("Animation overview", IconKind.Zap, () => Resolve<AnimationViewModel>()));
        Pages.Add(("Dialogs overview", IconKind.MessageCircle, () => Resolve<DialogsViewModel>()));
        Pages.Add(("Popover overview", IconKind.MessageSquare, () => Resolve<PopoverViewModel>()));
        Pages.Add(("Cards overview", IconKind.Square, () => Resolve<CardsViewModel>()));
        Pages.Add(("ScrollViewer overview", IconKind.ScrollText, () => Resolve<ScrollViewerDemoViewModel>()));
        Pages.Add(("Misc overview", IconKind.Wrench, () => Resolve<MiscViewModel>()));

        // Per-component pages — one per entry registered in ComponentDemos.All.
        foreach (var entry in ComponentDemos.All)
        {
            var captured = entry;
            Pages.Add((captured.Name, captured.Icon, () =>
            {
                var vm = Resolve<ComponentPageViewModel>();
                vm.DisplayName = captured.Name;
                vm.Body = captured.Build();
                return vm;
            }));
        }
    }

    protected override Task OnInitializedAsync(CancellationToken cancellationToken)
    {
        DisplayName = Title;
        return ActivateItemAsync(Pages[0].Factory());
    }

    public async Task NavigateTo(int index)
    {
        if (index < 0 || index >= Pages.Count) return;
        var previous = ActiveItem;
        await ActivateItemAsync(Pages[index].Factory());
        if (previous is not null && !ReferenceEquals(previous, ActiveItem))
            await DeactivateItemAsync(previous, close: true);
    }
}
