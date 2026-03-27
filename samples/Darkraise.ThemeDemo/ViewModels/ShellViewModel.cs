using System.Windows.Input;
using Darkraise.Mvvm;
using Darkraise.Mvvm.Attributes;
using Darkraise.WpfEx;
using Darkraise.WpfEx.Theming;
using RelayCommand = Darkraise.Mvvm.RelayCommand;

namespace Darkraise.ThemeDemo.ViewModels;

[RootViewModel]
public class ShellViewModel : OneActiveConductor<DarkraiseScreen>
{
    private string _themeStatusText = $"Theme: {ThemeManager.CurrentTheme}";
    private bool _useVerticalTabs = true;

    public ShellViewModel()
    {
        DisplayName = "Darkraise Theme Gallery";
        ToggleThemeCommand = new RelayCommand(ToggleTheme);
        ToggleVerticalTabsCommand = new RelayCommand(() => UseVerticalTabs = !UseVerticalTabs);

        Items.Add(new FontDemoViewModel());
        Items.Add(new ColorsDemoViewModel());
        Items.Add(new TypographyDemoViewModel());
        Items.Add(new ButtonsDemoViewModel());
        Items.Add(new TextInputDemoViewModel());
        Items.Add(new SelectionDemoViewModel());
        Items.Add(new ListsDemoViewModel());
        Items.Add(new ContainersDemoViewModel());
        Items.Add(new RangeDemoViewModel());
        Items.Add(new MenusDemoViewModel());
        Items.Add(new IconsDemoViewModel());
        Items.Add(new AnimationDemoViewModel());
        Items.Add(new DialogDemoViewModel());
        Items.Add(new ModalDialogDemoViewModel());
        Items.Add(new MiscDemoViewModel());
    }

    public ICommand ToggleThemeCommand { get; }
    public ICommand ToggleVerticalTabsCommand { get; }

    public bool UseVerticalTabs
    {
        get => _useVerticalTabs;
        set => Set(ref _useVerticalTabs, value);
    }

    public string ThemeStatusText
    {
        get => _themeStatusText;
        private set => Set(ref _themeStatusText, value);
    }

    protected override async Task OnInitializedAsync(CancellationToken cancellationToken)
    {
        await base.OnInitializedAsync(cancellationToken);
        if (Items.Count > 0)
            await ActivateItemAsync(Items[0], cancellationToken);
    }

    private void ToggleTheme()
    {
        ThemeManager.ToggleTheme();
        ThemeStatusText = $"Theme: {ThemeManager.CurrentTheme}";
    }
}
