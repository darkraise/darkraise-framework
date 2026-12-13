# Getting Started with Darkraise.Win32UI

Darkraise.Win32UI is a desktop UI framework built directly on Win32 and Direct2D — no WPF, no WinForms, no third-party
packages. You describe UIs as control trees (usually through the fluent `View.*` builder API), bind them to ViewModels,
and the framework handles windowing, layout, theming, input, and rendering.

Requirements: Windows 10 or later, .NET 10 SDK.

## 1. Project setup

Create a Windows executable project and reference `Darkraise.Win32UI` (the core `Darkraise` library comes with it):

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <TargetFramework>net10.0-windows</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="path/to/darkraise-framework/src/Darkraise.Win32UI/Darkraise.Win32UI.csproj" />
  </ItemGroup>
</Project>
```

## 2. A minimal application

Four files: an entry point, an application class, a ViewModel, and a View.

### Program.cs

```csharp
namespace HelloApp;

public static class Program
{
    [STAThread]
    public static void Main() => new App().Run();
}
```

`Run()` blocks until the application shuts down. It creates the DI container, calls your `ConfigureServices` and
`Configure` overrides, scans the configured assemblies for ViewModels, shows the root window, and pumps the message
loop.

### App.cs

```csharp
using Darkraise.DependencyInjection;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Theming;

namespace HelloApp;

public class App : DarkraiseApplication
{
    protected override void ConfigureServices(IServiceRegistry services)
    {
        services.AddSingleton<IGreetingService, GreetingService>();
    }

    protected override void Configure(ApplicationConfiguration config)
    {
        config.ApplicationName = "Hello Win32UI";
        config.Theme = AppTheme.Dark;
        config.Accent = AccentPreset.Blue;
        config.Assemblies = [typeof(App).Assembly];
    }
}
```

Your services are registered first; the framework then calls `AddWin32UI()` with idempotent semantics, so a consumer
registration of `IDialogService` (or `IUIDispatcher`, `IApplicationContext`) wins over the framework default.

### ViewModels/ShellViewModel.cs

Exactly one ViewModel must carry `[RootViewModel]` — it becomes the content of the root window. Other ViewModels are
registered with `[SingletonViewModel]`, `[TransientViewModel]`, or `[ScopedViewModel]`.

```csharp
using Darkraise.Mvvm;
using Darkraise.Mvvm.Attributes;

namespace HelloApp.ViewModels;

[RootViewModel]
public class ShellViewModel : DarkraiseScreen
{
    private string _status = "Ready";

    public string Status
    {
        get => _status;
        set => Set(ref _status, value);
    }

    public void Greet() => Status = $"Hello from Win32UI at {DateTime.Now:T}";
}
```

### Views/ShellView.cs

Views derive from `ViewBase<TViewModel>` and build a control tree in `BuildView`. Resolution is by convention:
`ShellViewModel` (in a `.ViewModels` namespace) maps to `ShellView` (in the sibling `.Views` namespace). Any
`ViewBase<T>` subclass found in the scanned assemblies is also registered automatically, and you can bind explicitly
with `DataTemplateBinder.Register<TViewModel, TView>()`. A missing View fails fast with a descriptive
`InvalidOperationException` instead of a blank window.

```csharp
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using HelloApp.ViewModels;

namespace HelloApp.Views;

public class ShellView : ViewBase<ShellViewModel>
{
    protected override Control BuildView(ShellViewModel vm) =>
        View.Stack(
                Orientation.Vertical,
                16,
                View.Label("Hello, Win32UI").FontSize(FontSize.Xl).Bold(),
                View.Label().Bind(vm, x => x.Status).Muted(),
                View.Button("Greet").OnClick(vm.Greet).Width(120)
            )
            .Padding(24);
}
```

Every control has a `View.*` factory (`View.Button`, `View.TextBox`, `View.DataGrid`, `View.Stack`, `View.Grid`,
`View.Card`, ...). Builders chain and convert implicitly to `Control`; call `.Build()` when you need the concrete
control instance. Common builder methods: `.Width/.Height/.Margin/.Padding`, `.Visible/.Enabled`,
`.Bind(source, x => x.Prop, apply)`, `.BindVisibility(source, x => x.Flag)`.

If you want a full application shell (sidebar navigation, title bar, pages) without writing view code, subclass
`AppShellViewModel` instead of `DarkraiseScreen`, mark the subclass `[RootViewModel]`, and declare pages in its
constructor — see `samples/Darkraise.Win32UIDemo` for a complete example.

## 3. ViewModel lifecycle

`DarkraiseScreen` provides the shared lifecycle used across the framework:

- `OnInitializedAsync(CancellationToken)` — once, on first activation. Load data here.
- `OnActivatedAsync(CancellationToken)` — every activation.
- `OnDeactivatedAsync(bool close, CancellationToken)` — every deactivation; `close: true` means permanent.

Plus common infrastructure: `Resolve<T>()` (DI resolution), `Logger`, `Dialog` (see below), `IsBusy` with
`RunBlockUITask(...)` overloads, `DisplayName` (used as the window title for the root ViewModel), and
`TryCloseAsync(bool?)` which invokes the framework-wired `CloseAction` to close the hosting window.

```csharp
protected override async Task OnInitializedAsync(CancellationToken cancellationToken)
{
    await RunBlockUITask(async () =>
    {
        Items = await Resolve<ICatalogService>().LoadAsync(cancellationToken);
    });
}
```

## 4. Theming

Initial theme axes are set in `Configure`:

```csharp
protected override void Configure(ApplicationConfiguration config)
{
    config.Theme = AppTheme.Dark;                  // Light | Dark
    config.Preset = ThemePreset.Default;           // Default | Flat | Windows
    config.Accent = AccentPreset.Blue;             // Default, Red, Orange, ... (or custom via ThemeManager.SetAccent(Color))
    config.Surface = SurfacePalette.Neutral;       // Neutral, Slate, Stone, Sand, Olive, ...
    config.Radius = Radius.Rounded;                // Sharp | Subtle | Rounded | Pill
    config.Density = Density.Comfortable;          // Compact | Comfortable | Spacious
    config.BackgroundStyle = BackgroundStyle.Solid; // Solid | Gradient
    config.WindowBorderIntensity = 2;              // 1-4: accent tint on the DWM edge border
    config.AccentTitleBar = false;                 // paint the caption strip in the accent color

    config.PersistTheme = true;                    // persist user theme changes across restarts
    config.SettingsFilePath = null;                // null = settings.json next to the executable
}
```

With `PersistTheme = true`, any runtime theme change is captured and saved (debounced) to the settings file and
restored on the next launch; the `Configure` values then only seed the very first run.

### Windows appearance

Open **Theme** in the Win32UI Demo and choose **Windows** to preview the preset with the current mode and accent.
**Use Windows settings** also selects System mode and resets the accent. **Reset accent** alone keeps the selected
appearance and mode. The preset uses the existing Win32UI controls and rendering paths. It requests Segoe UI
Variable, uses 4 px corners on rounded fields and buttons, and keeps elevated shadows for floating surfaces.

For a new application set these values in `Configure`.

```csharp
config.Preset = ThemePreset.Windows;
config.Surface = SurfacePalette.Neutral;
config.Accent = AccentPreset.Default;
config.PersistTheme = true;
```

The Neutral palette supplies the Windows light and dark surfaces. Other palettes keep their own colors.
The default accent follows the [desktop colorization](https://learn.microsoft.com/en-us/windows/win32/api/dwmapi/nf-dwmapi-dwmgetcolorizationcolor)
hue and adjusts lightness for readable text. To keep an application color, choose an explicit accent.
Light and dark mode remain independent. Call `ThemeManager.SetMode(ThemeMode.System)` to follow Windows.
This preset does not implement Windows contrast themes.

Applications can offer a standalone picker next to an existing settings panel. Keep both controls in the same
view so the panel can synchronize the picker when the preset changes. Use arrows or Home and End to switch.

```csharp
var settings = new ThemeSettings();
var picker = settings.CreatePresetPicker();
panel.Add(picker);
panel.Add(settings);
```

For an existing installation with saved settings, call `ThemeManager.SetPreset(ThemePreset.Windows)` to
switch at runtime. Unknown and retired preset names still fall back to Default.

### App zoom

```csharp
config.EnableZoom = true;        // Ctrl+= / Ctrl+- / Ctrl+0 zoom every window
config.PersistZoom = true;       // with EnableZoom: the level survives restarts ("zoom" section of the settings file)
config.StartupZoomLevel = null;  // a level for this run only, never saved (tests, captures)
```

The level runs on VS Code's ladder, −8..+8 with a factor of 1.2 per step. Drive it from code through the static
`AppZoom` (`Darkraise.Win32UI.Core`): `ZoomIn()`, `ZoomOut()`, `Reset()`, `SetLevel(n)`, `Percent` for a label and
`Changed` to follow it. While a shortcut recorder is listening, set `AppZoom.ChordsSuspended = true` so pressing
Ctrl+= records the chord instead of zooming. The zoom chords are checked before `Window.AppPreviewKeyDown`, which
stays free for the app.

Change the theme at runtime through the static `ThemeManager`:

```csharp
using Darkraise.Win32UI.Theming;

ThemeManager.SetTheme(AppTheme.Light);
ThemeManager.SetAccent(AccentPreset.Violet);
ThemeManager.SetSurface(SurfacePalette.Slate);
ThemeManager.SetRadius(Radius.Subtle);
ThemeManager.TokensChanged += () => { /* react to any theme change */ };
```

`View.ThemeSettings()` builds the standard settings panel. The application chooses whether to expose the preset picker.

## 5. Dialogs

Every `DarkraiseScreen` exposes a `Dialog` property (an `IDialogService`, replaceable in DI):

```csharp
await Dialog.ShowMessageAsync("Export finished.", "Export", MessageIcon.Information);
await Dialog.ShowErrorAsync("Could not connect to the server.");
var confirmed = await Dialog.ShowConfirmationAsync("Delete this item?", "Confirm");
var result = await Dialog.ShowDialogAsync("Save changes?", "Unsaved", DialogButtons.YesNoCancel, MessageIcon.Warning);
```

Custom dialogs host any ViewModel (with its View resolved the usual way) in a modal window. The ViewModel closes
itself with `TryCloseAsync(true/false)`, which becomes the returned `bool?`:

```csharp
var editor = Resolve<UserEditorViewModel>();
bool? saved = await Dialog.ShowCustomAsync(editor);
```

## 6. Multiple windows and shutdown modes

Secondary windows are plain `Window` instances hosting a View:

```csharp
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Mvvm;

public void OpenAbout()
{
    var vm = Resolve<AboutViewModel>();
    var window = new Window
    {
        Title = "About",
        Width = 480,
        Height = 320,
    };
    window.Add(DataTemplateBinder.CreateViewForModel(vm)!);
    vm.CloseAction = _ => window.Close();
    window.Show();
    _ = vm.ActivateAsync();
}
```

When the application exits is controlled by `ShutdownMode` (set via `config.ShutdownMode`, default
`OnLastWindowClose`):

- `OnLastWindowClose` — exit when the last open window closes.
- `OnMainWindowClose` — exit when `Window.MainWindow` (the root window by default) closes, regardless of other windows.
- `OnExplicitShutdown` — keep running until `DarkraiseApplication.Shutdown()` is called.

Modal dialogs never terminate the application, and closing a window disposes its whole control tree (bindings
included), so windows can be opened and closed freely without leaks. The initial root window size comes from
`config.WindowWidth` / `config.WindowHeight` (defaults 1200x800).

## 7. Unhandled exceptions and exit codes

Exceptions escaping event handlers, layout, paint, or marshaled callbacks on the UI thread hit a dispatch boundary.
Override `OnUnhandledException` on the application to decide what happens; returning `true` swallows the exception and
keeps the app running, returning `false` (the default) tears the application down and rethrows out of `Run()`:

```csharp
protected override bool OnUnhandledException(Exception exception)
{
    File.AppendAllText("crash.log", exception.ToString());
    return true;
}
```

The same boundary is available as an event when you are not subclassing:

```csharp
using Darkraise.Win32UI.Core;

MessageLoop.UnhandledDispatchException += (_, e) =>
{
    Log(e.Exception);
    e.Handled = true;
};
```

To exit programmatically with a specific exit code:

```csharp
DarkraiseApplication.Shutdown(2);
```

The message loop unwinds, teardown runs, and `Environment.ExitCode` is set to the code, so scripts and CI can observe
it.

## 8. Single instance

```csharp
protected override void Configure(ApplicationConfiguration config)
{
    config.SingleInstance = true;
}
```

A second launch detects the running instance (via a named cross-process guard keyed on `ApplicationName`) and returns
from `Run()` immediately instead of opening another copy.

## 9. NativeAOT

`Darkraise.Win32UI` is AOT-compatible (`IsAotCompatible`). The default ViewModel/View discovery uses reflection-based
assembly scanning (`Run()` is annotated `[RequiresUnreferencedCode]`), which the trimmer cannot see through — so for
AOT builds register your ViewModel-to-View pairs explicitly before `Run()`:

```csharp
public static class Program
{
    [STAThread]
    public static void Main()
    {
        DataTemplateBinder.Register<ShellViewModel, ShellView>();
        ViewLocator.Register<ShellViewModel, ShellView>();
        new App().Run();
    }
}
```

Explicit registration keeps the View types (and their parameterless constructors) rooted through trimming and skips
the convention lookup. Keep `config.Assemblies = [typeof(App).Assembly]` so attribute scanning only touches your app
assembly.

ViewModels themselves are constructed through the DI container by reflection, so the trimmer must also keep your app
assembly's constructors. The simplest reliable setup — required if you stay on attribute/convention scanning instead
of explicit registration — is rooting the app assembly in your `.csproj`:

```xml
<ItemGroup>
  <TrimmerRootAssembly Include="MyApp" />
</ItemGroup>
```

Views compiled from `.draml` markup are the exception (see "Compiled views" in §10): the generated code constructs
controls and wires bindings directly, with no reflection, so compiled views work under trimming without any
`TrimmerRootAssembly` entry — only ViewModel/DI scanning and runtime-parsed markup need rooting.

Set `<PublishAot>true</PublishAot>` in the `.csproj` rather than passing `-p:PublishAot=true` on the command line
(the CLI property propagates into referenced projects, and the netstandard2.0 `.drui` source generator cannot be
AOT-compiled). Then publish:

```bash
dotnet publish -c Release -r win-x64
```

## 10. draml — XML markup views

Instead of (or alongside) C# builders, views can be declared in draml, an XML markup loaded at runtime (or compiled
at build time — see "Compiled views" below):

```xml
<View>
  <Stack Gap="Md" Padding="16">
    <Label Text="Sign in" FontSize="Lg" Bold="true" />
    <TextBox Name="user" Text="{Bind UserName}" Placeholder="Email" Width="260" />
    <CheckBox Text="Remember me" IsChecked="{Bind Remember}" />
    <Inline Gap="Sm">
      <Button Text="Sign in" Variant="Primary" Command="SignInCommand" />
      <Button Text="Cancel" Command="CancelCommand" />
    </Inline>
  </Stack>
</View>
```

```csharp
var view = DramlView.Parse(xml, viewModel);          // or DramlView.LoadFile("Views/Login.draml", vm)
window.Add(view.Root);
var userBox = view.Find<TextBox>("user");            // Name="user" in markup
```

The rules in brief:

- `<View>` wraps exactly one root control. Element names are registered controls (22 built-ins — containers:
  Stack, Inline, Panel, Center, WrapPanel, UniformGrid, ScrollViewer, Card; leaves: Label, Button, TextBox,
  CheckBox, RadioButton, ToggleSwitch, Slider, ProgressBar, Icon, Divider, Badge, ComboBox; item hosts:
  SegmentedControl, TabControl).
- `GridPanel` takes `Rows`/`Columns` definition lists (`Auto`, `*`, `2*`, pixel numbers) and children place
  themselves with attached attributes: `<Label GridPanel.Row="1" GridPanel.Column="0" GridPanel.ColumnSpan="2" />`.
- `DataGrid` declares columns in markup:
  `<DataGrid ItemsSource="{Bind Rows}"><Column Header="Name" Bind="Name" Flex="1" /></DataGrid>` — `Bind`
  names the row property, `Format` applies `IFormattable` formatting; editors stay code-only.
- Item hosts take named non-control children:
  `<SegmentedControl SelectedIndex="1"><Segment Text="Dark" Icon="Moon" /></SegmentedControl>` and
  `<TabControl><Tab Header="General"><Stack>…</Stack></Tab></TabControl>` — a `<Tab>` hosts one nested
  control subtree, and bindings inside it work normally.
- Attributes are typed properties: ints, doubles, bools, enum member names, colors (`#RGB`/`#RRGGBB`/`#AARRGGBB`),
  and `Margin`/`Padding` shorthand (`"8"`, `"8,4"`, `"1,2,3,4"`). Common attributes on every element:
  `Name`, `Command`, `Width`, `Height`, `Margin`, `Padding`, `Visible`, `Enabled`, `BorderColor`, `CornerRadius`.
- `Stack` is vertical and `Inline` horizontal (both take `Gap`/`Align`/`Justify`); there is no `Orientation` attribute.
- `{Bind Prop}` binds to an `INotifyPropertyChanged` DataContext — one-way, or two-way for `TextBox.Text`,
  `CheckBox.IsChecked`, `ToggleSwitch.IsOn`, and `Slider.Value`. `Command="Prop"` resolves an `ICommand`
  property, wires `Click`, and drives `Enabled` from `CanExecute`.
- Any container repeats a template per item of a bound collection:
  `<Stack ItemsSource="{Bind Files}"><ItemTemplate><Label Text="{Bind Name}" /></ItemTemplate></Stack>` —
  the item becomes the template's DataContext (`{Bind .}` for primitives), `ObservableCollection` changes
  rebuild the children, and `CommandParameter="{Bind .}"` passes the item to commands. `Visible`/`Enabled`/
  `Width`/`Height` and the selection indexes (`SelectedIndex`, `ActiveTabIndex`) are bindable too.
- `DramlView.WatchFile("Views/Login.draml", vm, view => Swap(view.Root))` re-parses on every save for a
  live-edit loop; parse errors keep the last good view and report through the error callback.
- `{Token Primary.Base}` references a live theme token on color attributes — it re-applies on every theme
  change and unhooks when the view is disposed. Register your own `{...}` handlers with
  `DramlRegistry.RegisterMarkupExtension(name, handler)`; a leading `{}` escapes literal brace text.
- Every markup mistake throws `DramlParseException` with the line and column — unknown elements, attributes,
  extensions, or token paths, bad values, duplicate names, and unresolvable bindings are never silent.
- Add your own controls with `DramlRegistry.RegisterElement(name, factory, setters, allowsChildren)` using the
  typed `DramlSetter` factories (`Int`, `Double`, `Bool`, `String`, `Enum<T>`, `Color`).

NativeAOT: control construction is trim-safe by construction (a hand-written registry, no reflection over
framework types). `{Bind}`/`Command` reflect over *your* DataContext, so `DramlView.Parse` is annotated
`[RequiresUnreferencedCode]` — root your app assembly (the same `TrimmerRootAssembly` line ViewModel scanning
needs). Verified end-to-end with a NativeAOT publish-and-run probe: rooted apps work fully; unrooted markup
bindings fail loudly at parse time with the missing member named. Compiled views (below) remove this rooting
requirement for build-time markup.

### Compiled views

The same markup can be compiled at build time instead of parsed at runtime. Reference the source generator as an
analyzer and declare your markup files as `AdditionalFiles`:

```xml
<ItemGroup>
  <ProjectReference
    Include="path/to/darkraise-framework/src/Darkraise.Win32UI.Generators/Darkraise.Win32UI.Generators.csproj"
    OutputItemType="Analyzer"
    ReferenceOutputAssembly="false" />
</ItemGroup>
<ItemGroup>
  <AdditionalFiles Include="**/*.draml" />
</ItemGroup>
```

Each file names its ViewModel on the root element — `<View ViewModel="MyApp.ViewModels.LoginViewModel">` — and that
type must derive from `Darkraise.Mvvm.DarkraiseScreen` (a compile error, DRUI012, otherwise). The generator emits
`public partial class <FileName> : ViewBase<TViewModel>` (file name = class name, global namespace) whose `BuildView`
is straight-line construction: typed property assignments, compiled `{Bind}` (one-way via INPC, two-way exactly where
the runtime language is two-way), and compiled `Command`/`CommandParameter` wiring. Compiled views resolve from
ViewModels like any hand-written `ViewBase<T>` subclass, and markup mistakes are build errors (diagnostics
DRUI001–DRUI014 with the exact line and column in the `.draml` file), not runtime exceptions.

Because the generated code contains no reflection, compiled views need no `TrimmerRootAssembly` for NativeAOT —
verified by publishing and running a native binary with no rooting at all (see §9).

A two-way `{Bind}` on `DatePicker.SelectedDate` writes back a `DateTime?`, so the bound ViewModel property must be
declared `DateTime?` (nullable) — a non-nullable `DateTime` property fails to compile against the generated code.

Some draml features stay runtime-only by design; using one in a compiled view is a DRUI008 error pointing you to
`DramlView.Parse`/`LoadFile` instead:

- `ItemsSource` + `<ItemTemplate>` repeaters
- `DataGrid` (markup columns) and `ImageView`
- markup extensions other than `{Bind}` — `{Token ...}` and consumer-registered extensions

(`Name` is accepted but has no compiled meaning — there is no `Find<T>` scope on a compiled view.)

## Design system

Every control in the framework follows one visual baseline: the [design system](design-system.md). It defines the
surface ladder, the token vocabulary, the interaction-state contract, the motion rules, and the accent "spine" that
marks the current item everywhere. Per-control design specs live in [`design/`](design/README.md), one file per
category (actions, text input, selection, overlays, ...), and each spec states exactly how its controls apply the
baseline.

You rarely need these documents to *use* the controls — the defaults *are* the design system — but they are the
reference when you style an app, pick tokens for custom drawing, or wonder why a control looks the way it does. The
theming entry points are the ones from §4: initial axes in `Configure` via `ApplicationConfiguration` (`config.Theme =
AppTheme.Dark`, `config.Accent = AccentPreset.Blue`, ...) and runtime switching through the static `ThemeManager`
(`ThemeManager.SetTheme(...)`, `ThemeManager.SetAccent(...)`).

## Where to go next

- `samples/Darkraise.Win32UIDemo` — every control, all variants and states, plus theming and shell navigation.
- [Known limitations](known-limitations.md) — current gaps and platform constraints.
