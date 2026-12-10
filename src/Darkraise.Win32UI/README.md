# Darkraise.Win32UI

A desktop UI framework built directly on Win32 and Direct2D. No WPF, no WinForms, no third-party packages — windows are
real `HWND`s, painting is hardware-accelerated through Direct2D and DirectWrite, and the whole framework is
NativeAOT compatible.

```bash
dotnet add package Darkraise.Win32UI
```

## Highlights

- **90+ themed controls** — buttons, inputs, selects, data grid, tree view, tabs, menus, dialogs, drawers, popovers,
  toasts, charts, calendars, color picker, and a full syntax-highlighting code editor with completion, diagnostics,
  folding, multi-caret and find/replace.
- **The image engine's Windows backends** — WIC codecs for JPEG, TIFF and GIF and DirectWrite text for the engine in `Darkraise`, enabled with `EngineOptions.UseWindowsImaging()`.
- **Fluent builder API** — compose views in C# through the static `View` factory, or write them in `.draml` markup and
  let [`Darkraise.Win32UI.Generators`](https://www.nuget.org/packages/Darkraise.Win32UI.Generators) compile them.
- **Convention-based MVVM** — `FooViewModel` resolves to `FooView`; screens get lifecycle hooks, DI resolution, logging
  and dialogs from the shared `Darkraise.Mvvm` layer.
- **Theming** — light and dark themes, accent presets, surface elevation tokens, runtime switching, and a CSS-like box
  model with shadows, corner radii and transitions.
- **Layout** — stack, dock, grid and flow managers, plus WPF-style `Grid`, `WrapPanel`, `UniformGrid`, `Canvas` and
  `Viewbox` panels.
- **Data binding** — one-way and two-way property binding, collection binding, and data templates.
- **Single instance** — `ApplicationConfiguration.SingleInstance` keeps one running copy; with `ForwardArguments`, a
  second launch hands its command line to it (`OnArgumentsForwarded`, after `OnStarted`) and its window comes forward.
  Start with `Run(args)` or `RunAot(args)` to make the command line available as `Arguments`.
- **Windows automation** — windows, UI elements, keyboard and mouse input, clipboard, screen capture and image search,
  OCR, triggers and dialogs (`Darkraise.Win32UI.Automation`), a script framework on top
  (`Darkraise.Win32UI.AutomationApp`), and local crash dumps (`Darkraise.Win32UI.Diagnostics.CrashDump`).

## Quick start

```csharp
// Program.cs
using Darkraise.Win32UI.Application;

public static class Program
{
    [STAThread]
    public static void Main() => new App().Run();
}

// App.cs
public class App : DarkraiseApplication
{
    protected override void ConfigureServices(IServiceRegistry services)
    {
        // Register your own services; AddWin32UI() runs afterwards and respects overrides.
    }

    protected override void Configure(ApplicationConfiguration config)
    {
        config.ApplicationName = "Hello Win32UI";
        config.Theme = AppTheme.Dark;
        config.Accent = AccentPreset.Blue;
        config.Assemblies = [typeof(App).Assembly];
    }
}

// ViewModels/ShellViewModel.cs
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

// Views/ShellView.cs — resolved by convention: ShellViewModel → ShellView
public class ShellView : ViewBase<ShellViewModel>
{
    protected override Control BuildView(ShellViewModel vm) =>
        View.Stack(
                Orientation.Vertical,
                16,
                View.Label("Hello, Win32UI").FontSize(FontSize.Xl).Bold(),
                View.Label().Bind(vm, x => x.Status).Muted(),
                View.Button("Greet").OnClick(vm.Greet)
            )
            .Padding(24);
}
```

`Run()` builds the DI container, scans the configured assemblies for view models, resolves the `[RootViewModel]` and its
view, then pumps the message loop until shutdown.

## Frame timings

```csharp
var frames = new List<FrameTimings>();
window.FrameTimed += frames.Add;

if (frames.Count > 0)
{
    FrameTimings last = frames[^1];
    Console.WriteLine($"layout {last.Layout.TotalMilliseconds} ms, paint {last.Paint.TotalMilliseconds} ms");
    Console.WriteLine($"present {last.Present.TotalMilliseconds} ms");
}
```

`Window.FrameTimed` reports one `FrameTimings` (namespace `Darkraise.Win32UI.Diagnostics`) for each frame the window
paints. `Layout` is the time spent in the outermost layout passes since the previous frame, and `LayoutPasses` how
many there were; `Record` is zero until the scene pipeline records; `Paint` runs from `BeginDraw` to the start of
`EndDraw`; `Present` is the `EndDraw` call, which includes Direct2D's flush of the recorded commands. `FrameNumber` counts the
window's frames from 1, and `IsPartial` says the frame repainted only part of the window.

`Layout` counts a pass that starts at the layout entry points: the window's client-area arrangement, a container's
`PerformLayout`, adding or removing a child and the host layouts a control requests. An override of `PerformLayout`
called directly from elsewhere, and work that is not a layout pass, such as repositioning the content of a scroll, are
not counted. Every figure is CPU wall time on the UI thread.

The counter is on exactly while the event has a subscriber; with none it costs one check per layout pass. The event is
raised after the paint has ended, so a handler's own time is in no counter, and a handler that invalidates or lays out
the window causes the next frame. Popup windows report nothing.

`MotionSettings.Override` replaces the system's animation setting for the whole process (`null`, the default, follows
the system).

To measure the five fixed scenes, run `tools/scenes.sh` on Windows or the `scenes` dispatch of `ci.yml`
(`tools/ci-dispatch.sh --expect-step "Fixed scenes" scenes=true`) from anywhere: `tests/Darkraise.Win32UI.Scenes/README.md`.

## Requirements

Targets `net10.0-windows` and requires Windows. Direct2D rendering needs a D3D-capable device; the framework falls back
gracefully on device loss.

## Documentation

- [Getting started](https://github.com/darkraise/darkraise-framework/blob/master/docs/win32ui/getting-started.md) —
  lifecycle, theming, dialogs, multi-window, shutdown modes, single instance, NativeAOT
- [Design system](https://github.com/darkraise/darkraise-framework/blob/master/docs/win32ui/design-system.md)
- [Extending controls](https://github.com/darkraise/darkraise-framework/blob/master/docs/win32ui/extending-controls.md)
- [Known limitations](https://github.com/darkraise/darkraise-framework/blob/master/docs/win32ui/known-limitations.md)

## License

MIT. Embedded icon geometry derives from the [Lucide](https://lucide.dev) icon set (ISC) — see
[THIRD-PARTY-NOTICES.md](https://github.com/darkraise/darkraise-framework/blob/master/THIRD-PARTY-NOTICES.md).
