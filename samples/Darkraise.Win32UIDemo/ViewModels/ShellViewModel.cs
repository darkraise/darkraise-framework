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
        //
        // Each entry is one component — the sidebar surfaces the framework's
        // controls one at a time so reviewers can see them in isolation.
        // Combined showcase galleries (Theming, Typography, multi-component
        // pages) will land later as a separate section.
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
