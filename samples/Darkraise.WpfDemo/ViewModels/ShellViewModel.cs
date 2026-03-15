using Darkraise.WpfEx;

namespace Darkraise.WpfDemo.ViewModels;

[RootViewModel]
public class ShellViewModel : DarkraiseConductor<DarkraiseScreen>.Collection.OneActive
{
    public ShellViewModel()
    {
        DisplayName = "Darkraise WPF Demo";

        Items.Add(new ControlsDemoViewModel());
        Items.Add(new CommandsDemoViewModel());
        Items.Add(new FormDemoViewModel());
        Items.Add(new DataGridDemoViewModel());
        Items.Add(new DiCqrsDemoViewModel());
        Items.Add(new LoggingDemoViewModel());
        Items.Add(new HtmlXPathDemoViewModel());
        Items.Add(new TextToolsDemoViewModel());
        Items.Add(new NetworkDemoViewModel());
        Items.Add(new GitDemoViewModel());
        Items.Add(new StringHelpersDemoViewModel());
        Items.Add(new UtilitiesDemoViewModel());
        Items.Add(new AutomationDemoViewModel());
        Items.Add(new SystemInfoDemoViewModel());
        Items.Add(new SoundMediaDemoViewModel());
        Items.Add(new DialogsMenusDemoViewModel());
        Items.Add(new FileToolsDemoViewModel());
    }

    protected override async Task OnInitializedAsync(CancellationToken cancellationToken)
    {
        await base.OnInitializedAsync(cancellationToken);

        if (Items.Count > 0)
            await ActivateItemAsync(Items[0], cancellationToken);
    }
}
