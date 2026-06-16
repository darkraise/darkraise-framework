using Darkraise.Mvvm;
using Darkraise.Mvvm.Attributes;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UIDemo.ViewModels;

namespace Darkraise.Win32UIDemo.ViewModels;

[RootViewModel]
public class ShellViewModel : OneActiveConductor<DarkraiseScreen>
{
    public string Title => "Darkraise Win32UI Demo";

    public List<(string Name, IconKind Icon, string Category, Func<DarkraiseScreen> Factory)> Pages { get; } = [];

    public ShellViewModel()
    {
        // Populate Pages in the constructor — ShellView.BuildView reads this
        // list before OnInitializedAsync runs, so deferring population to the
        // async init would render an empty sidebar.
        //
        // Each entry is one component — the sidebar surfaces the framework's
        // controls one at a time so reviewers can see them in isolation.
        // The list is sorted alphabetically by name, with the Theme settings
        // page pinned at the top since it's the settings entry, not a control.
        var ordered = ComponentDemos
            .All.OrderByDescending(e => e.Name == "Theme")
            .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var entry in ordered)
        {
            var captured = entry;
            Pages.Add(
                (
                    captured.Name,
                    captured.Icon,
                    captured.Category,
                    () =>
                    {
                        var vm = Resolve<ComponentPageViewModel>();
                        vm.DisplayName = captured.Name;
                        vm.Body = captured.Build();
                        return vm;
                    }
                )
            );
        }
    }

    protected override Task OnInitializedAsync(CancellationToken cancellationToken)
    {
        DisplayName = Title;
        return ActivateItemAsync(Pages[0].Factory());
    }

    public async Task NavigateTo(int index)
    {
        if (index < 0 || index >= Pages.Count)
            return;
        var previous = ActiveItem;
        await ActivateItemAsync(Pages[index].Factory());
        if (previous is not null && !ReferenceEquals(previous, ActiveItem))
            await DeactivateItemAsync(previous, close: true);
    }
}
