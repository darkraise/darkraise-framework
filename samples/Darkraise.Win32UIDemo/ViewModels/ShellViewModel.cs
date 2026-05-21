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
            ("Toggles", () => Resolve<TogglesViewModel>()),
            ("Form Inputs", () => Resolve<FormInputsViewModel>()),
            ("Pickers", () => Resolve<PickersViewModel>()),
            ("Status & Indicators", () => Resolve<StatusIndicatorsViewModel>()),
            ("Feedback", () => Resolve<FeedbackViewModel>()),
            ("Containers", () => Resolve<ContainersViewModel>()),
            ("Overlays", () => Resolve<OverlaysViewModel>()),
            ("Layout Primitives", () => Resolve<LayoutPrimitivesViewModel>()),
            ("Page Chrome", () => Resolve<PageChromeViewModel>()),
            ("Charts & Data", () => Resolve<ChartsDataViewModel>()),
            ("Utilities", () => Resolve<UtilitiesViewModel>()),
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

    public async Task NavigateTo(int index)
    {
        if (index < 0 || index >= Pages.Count) return;

        // Each demo page is a fresh transient instance — keeping the previous one inside the
        // conductor's Items collection would root every page tree we ever visited. Close the
        // outgoing page so the conductor releases its reference and the GC can reclaim the
        // entire view + ViewModel graph the next time it runs.
        var previous = ActiveItem;
        await ActivateItemAsync(Pages[index].Factory());
        if (previous is not null && !ReferenceEquals(previous, ActiveItem))
            await DeactivateItemAsync(previous, close: true);
    }
}
