# Darkraise.WpfEx

The WPF framework: conventions, architecture, samples, namespaces. Read it before you change a file here, a WPF view of
`samples/Darkraise.ThemeDemo`, or a WPF consumer.

### WPF Conventions
- **DynamicResource for theme-switchable values** (brushes, styles), **StaticResource inside theme dictionaries** (color-to-brush binding within a single theme file)
- **Resource key naming** — `Darkraise.Category.Subcategory.Variant` (e.g., `Darkraise.Brush.Primary.Hover`, `Darkraise.Spacing.Md`, `Darkraise.Style.Button.Icon`)
- **Convention-based MVVM** — `FooViewModel` resolves to `FooView` (namespace `.ViewModels` → `.Views`)
- **ViewModel lifecycle** — `OnInitializedAsync` (once) → `OnActivatedAsync` (each activation) → `OnDeactivatedAsync` (each deactivation)
- **Pure triggers for control states** — No Storyboards, no VisualStateManager in control templates

### Architecture

- **Darkraise.WpfEx** - WPF framework (zero third-party deps, custom MVVM):
  - `DarkraiseApplication`, `ApplicationBootstrapper`, `ApplicationConfiguration`, `ApplicationExitCodes`, `DarkraiseTheme` (static: `SetPrimaryColor`/`ResetPrimaryColor`, font customization), `RelayCommand`/`RelayCommand<T>`
  - **Mvvm/** - WPF-specific MVVM: `IWindowManager`, `WindowManager`, `ViewLocator` (convention: `FooViewModel` → `FooView`), `ViewModelPresenter`, `DataTemplateBinder` (the `IScreen`/`IConductor`/`OneActiveConductor` abstractions come from core `Darkraise.Mvvm`)
  - **Theming/** - `ThemeManager` (Light/Dark runtime switching), `AppTheme`, `AppAccent` (15 preset accents: Red→Rose), `AccentColor`, `DarkraiseThemeDictionary` (XAML Theme/Accent properties), `ColorHelper` (RGB↔HSL, WCAG luminance, contrast), `WindowChromeHelper`. 30 themed control styles in `Themes/Controls/`.
  - **Dialogs/** - `IDialogService`, `WindowDialogService` (default impl using `IWindowManager`), `DialogResult`, `MessageIcon`, `DialogButtons`, `DialogSettings`, `MessageDialogViewModel`/`MessageDialogView`
  - Uses core `DarkraiseScreen` (lifecycle: `OnInitializedAsync`/`OnActivatedAsync`/`OnDeactivatedAsync`, `Resolve<T>()`, `Logger`, `Dialog`, `IsBusy`/`RunBlockUITask`) — defined in `Darkraise.Mvvm`, not WpfEx
  - **Controls/** - `DarkraiseIcon` (`IconKind` ~1900 icons from the Lucide set, `IconData`, `GeometryKey` for custom geometry resources, `IsFilled`, `StrokeThickness`, static Geometry caching), `Animate` (`AnimationType`: Spin/Bounce/Pulse/Ping, `IsActive`, `Duration`), `HotKey` (record struct), `HotKeyTextBox`, `NumericTextBox`, `Pagination`
  - Converters (`BooleanConverterBase<T>`, `CasingConverter`, `EqualityToBooleanConverter`, `InverseBooleanToVisibilityConverter`, `NullableToVisibilityConverter`, `TotalPageToVisibilityConverter`), Extensions (`DataGridAssist`, `TextBoxAssist`)
  - ViewModel bases: `CollectionViewModelBase`, `ListViewModelBase` (with default `IDialogService`-based `ShowEditor`/`DeleteConfirmation`), `EditorViewModelBase`, `PaginationViewModel`
  - Utils: `ResourceMutex` (single-instance), `ViewModelDetector`, `ViewModelRegistration`
  - Attributes: `[Editor]` (WpfEx-specific, extends core `TransientViewModel`); `[RootViewModel]` and `[ViewModel]` come from core `Darkraise.Mvvm`

## Common Patterns

### WPF Application

```csharp
// App.xaml.cs — DarkraiseApplication handles DI, ViewModel scanning, view registration
public class App : DarkraiseApplication
{
    protected override void ConfigureServices(IServiceRegistry services)
    {
        services.AddSingleton<IMyService, MyService>();
    }
}

// ViewModel — use Resolve<T>(), Logger, lifecycle hooks, IsBusy
[RootViewModel]  // marks as the root shell ViewModel
public class ShellViewModel : OneActiveConductor<DarkraiseScreen>
{
    protected override async Task OnInitializedAsync(CancellationToken ct)
    {
        await ActivateItemAsync(Resolve<HomeViewModel>());
    }
}

public class HomeViewModel : DarkraiseScreen
{
    protected override async Task OnInitializedAsync(CancellationToken ct)
    {
        await RunBlockUITask(async () =>
        {
            var service = Resolve<IMyService>();
            Logger.Information("Loading data...");
        });
    }
}
```

### Dialogs (WpfEx)

```csharp
// From any DarkraiseScreen ViewModel — use the Dialog property
await Dialog.ShowMessageAsync("Operation completed.", "Success", MessageIcon.Information);
await Dialog.ShowErrorAsync("Something went wrong.");
var confirmed = await Dialog.ShowConfirmationAsync("Delete this item?", "Confirm");
var result = await Dialog.ShowDialogAsync("Save changes?", "Unsaved", DialogButtons.YesNoCancel, MessageIcon.Warning);

// ListViewModelBase<T, TEditor> has default ShowEditor/DeleteConfirmation via IDialogService
// Override is no longer required — dialogs work out of the box
public class UsersViewModel : ListViewModelBase<User, UserEditorViewModel>
{
    protected override string EntityName => "User";
    protected override Task<bool> DeleteItem(User item) => _repo.DeleteAsync(item);
    protected override Task<DataSourceResult<User>?> GetDataSourceAsync(int page) => _repo.GetPageAsync(page);
}
```

### Icons (WpfEx)

```xml
<!-- Built-in icon by kind -->
<controls:DarkraiseIcon Kind="Heart" Size="24" IsFilled="True" />
<controls:DarkraiseIcon Kind="LoaderCircle" Size="16" StrokeThickness="2.5" />

<!-- System geometry resource -->
<controls:DarkraiseIcon GeometryKey="Darkraise.Geometry.Dialog.Information" Size="32" />

<!-- Icon button -->
<Button Style="{DynamicResource Darkraise.Style.Button.Icon}">
    <controls:DarkraiseIcon Kind="Save" Size="16" />
</Button>
```

### Animation (WpfEx)

```xml
<!-- Spin — loading spinner -->
<controls:Animate Type="Spin">
    <controls:DarkraiseIcon Kind="LoaderCircle" Size="24" />
</controls:Animate>

<!-- Pulse — skeleton/loading placeholder -->
<controls:Animate Type="Pulse" Duration="0:0:3">
    <Border Height="20" Background="{DynamicResource Darkraise.Brush.Surface.2}" CornerRadius="4" />
</controls:Animate>

<!-- Ping — notification badge -->
<controls:Animate Type="Ping">
    <Border Width="12" Height="12" CornerRadius="6" Background="{DynamicResource Darkraise.Brush.Error}" />
</controls:Animate>

<!-- Toggle animation on/off -->
<controls:Animate Type="Bounce" IsActive="{Binding IsAnimating}">
    <controls:DarkraiseIcon Kind="ArrowDown" Size="24" />
</controls:Animate>
```

### Theming (WpfEx)

```xml
<!-- App.xaml — apply theme via DarkraiseThemeDictionary -->
<Application.Resources>
    <theming:DarkraiseThemeDictionary Theme="Dark" Accent="Blue" />
</Application.Resources>
```

```csharp
// Runtime theme switching
ThemeManager.SetTheme(AppTheme.Dark);
ThemeManager.ToggleTheme();

// Custom primary color override
DarkraiseTheme.SetPrimaryColor(Colors.Teal);
DarkraiseTheme.ResetPrimaryColor();
```

## Namespaces

WpfEx root namespace: `Darkraise.WpfEx`. Key sub-namespaces: `Theming`, `Mvvm`, `Dialogs` (`.ViewModels`, `.Views`) (types exported to root namespace via file-scoped `namespace Darkraise.WpfEx`).
