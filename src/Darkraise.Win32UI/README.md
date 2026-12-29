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
- **Asset controls** — a virtualised thumbnail grid, an image inspector, a 3D model view drawn with Direct3D 11 and its
  inspector tree, and an audio waveform with playback, over the asset catalogue, thumbnails and readers in `Darkraise`.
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
  OCR, triggers and dialogs (`Darkraise.Win32UI.Automation`), and local crash dumps
  (`Darkraise.Win32UI.Diagnostics.CrashDump`).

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

## Asset controls

```csharp
var services = new ServiceContainer();
services.AddAssets(options =>
{
    options.SvgRasterizer = Direct2DSvgRasterizer.TryCreate();
    options.AudioDecoders = AudioDecoderRegistry.CreateDefault().WithWindowsAudio();
});
ThumbnailService thumbnails = services.GetRequiredService<ThumbnailService>();

ThumbnailGrid grid = View.ThumbnailGrid()
    .ItemCount(entries.Count)
    .ItemLabel(index => Path.GetFileName(entries[index].Path))
    .ThumbnailLoader(
        (index, size, cancellationToken) => thumbnails.GetThumbnailAsync(entries[index], size, cancellationToken)
    )
    .Build();
```

These controls show what `Darkraise.Assets` catalogues (`entries` above is an `AssetCatalog` query); each has a builder
on `View`.

- **`ThumbnailGrid`** is a virtualised grid (or list, `ThumbnailGridView.List`) over any number of items: the host gives
  the count, a label, a detail line and a glyph per index, and a loader. Only the cells near the viewport ask for their
  thumbnails, at `ThumbnailSize` (32 to 512), and a cell that scrolls away cancels its request. It selects one item or
  many, raises `ItemActivated` on a double click or Enter, and takes a context menu per item.
- **`ImageInspector`** shows one premultiplied BGRA8 image fitted or zoomed up to 6400%, panned by a drag or the arrows,
  over a checkerboard or a solid backdrop, with a pixel grid at a high zoom, one channel at a time, a readout of the
  pixel under the pointer and, for a sprite sheet, its `Regions`. An animated image plays and steps frame by frame.
- **`ModelView`** shows a model under a turntable camera (drag to orbit, Shift or the middle button to pan, the wheel to
  zoom, a double click to frame it), prepared and drawn off the UI thread, at a lower resolution while the camera
  moves. It draws shaded, as a wireframe or both, with a floor grid, an axes gizmo and the skeleton, and plays the
  model's clips. `ModelRenderers.CreateDefault()` gives it `Direct3DRenderer`, which draws with Direct3D 11 into an
  offscreen target, or the software renderer where no hardware device can be created.
- **`ModelInspector`** is a tree of what a model holds: counts, nodes, meshes, materials with their texture slots,
  clips and the load report; activating a loaded texture raises `TextureActivated`.
- **`WaveformView`** shows an audio file's `WaveformPeaks`, a lane per channel, with a playhead and a caption. Given an
  `AudioPlayer`, which plays an `AudioStream` through WASAPI, it follows the player and seeks it.

`Direct2DSvgRasterizer` draws SVG through Direct2D (Windows 10 version 1703 and later), which knows a subset of SVG; its
`TryCreate` returns null where Direct2D has none. `WithWindowsAudio()` adds MP3 through Media Foundation to an
`AudioDecoderRegistry`, and `AddWindowsAudio()` registers that registry.

## Web pages

```csharp
WebView web = View.WebView().Source(path).AutoReload().OnNavigationRequested((_, e) => links.Add(e.Location)).Build();
web.Loaded += (_, _) =>
{
    foreach (PageReportItem item in web.Report.Items)
        issues.Add($"{item.Kind}: {item.Message}");
};
```

**`WebView`** shows a local HTML page through the portable renderer of `Darkraise` (`Darkraise.Css`, `Darkraise.Layout`,
`Darkraise.Scripting`, `Darkraise.Web`), painted with Direct2D and measured with DirectWrite: HTML, a declared subset of
CSS with flexbox, grid and tables, images (SVG through `Direct2DSvgRasterizer`), selection and copy, focus and keys, the
drawn form controls, zoom, and the page's classic scripts with the DOM of `src/Darkraise/Web/README.md`.

- It reads local files and `data:` URIs only, never the network, a UNC share or a device. What it blocked, missed or does
  not support is in `Report`; nothing fails silently.
- A link that leaves the page raises `NavigationRequested` and opens nothing by itself: check `Location` before opening
  it. A `#fragment` link scrolls in the page, as `ScrollToFragment` does.
- A link with `download` to bytes of the page's own (`blob:`, `data:`) saves them, for a click or a key press only and one file
  for each: the view always shows the system's save dialog, with the page's suggestion made a safe name, writes the file
  beside its place, marks it as from the web and renames it, and tells the user when that fails. The dialog opens once
  Enter and Space are up, so that a key held down does not answer it, and not at all if one stays down for three seconds. The page never learns the path or what came of it.
- Scripts run in the page's own engine under time and memory limits, on the UI thread; `RunsScripts = false` leaves them out.
  Their errors are in `Report`, and `ReportChanged` tells of one that comes after `Loaded`, four times a second at most.
  `TitleChanged` tells when a script changed `Title` after `Loaded`.
- A page's `alert`, `confirm` and `prompt` show dialogs titled "Message from the page". `window.open` raises `NavigationRequested`
  with `NewWindow`, and `window.print` raises `PrintRequested`; the view opens and prints nothing itself.
  Their timers run by themselves: the view takes frame ticks only for what is due within 50 ms, and sleeps otherwise.
- The page hears every key before the view acts on it, a letter, a lone modifier and a release included, and a script can
  refuse one, Ctrl+C and the zoom keys too. It does not hear a key held with Alt (but for Alt+Down), a key an input method
  takes, or a shortcut the window's `PreviewKeyDown` claims.
- Ctrl+F or F3 opens a find bar in the page's top right corner (`ShowFindBar`, which can take the text, and
  `CloseFindBar`): it highlights every match, F3
  and Enter go to the next one, with Shift to the one before, and Escape closes it. `UsesFindBar = false` leaves the keys to
  the host.
- The `title` of what the pointer rests on, or an SVG element's `title` child, shows in a `Tooltip`; the live text box of a
  focused field shows none.
- The focused text field gets a live text box over it, for the caret, the selection and input methods; with
  `UsesLiveEditor = false`, as for a capture, the page draws the field and takes what is typed itself.
- `AutoReload` loads the page again 200 ms after its file, or a local style sheet, script or image it read, changes, with
  the scroll position kept; where the folder was replaced or its drive tells of no changes, up to a second later. A file
  that is written without a pause loads the page about once a second. `LoadFailed` says why a page could not be read; the view
  then shows no page.
- `prefers-color-scheme` follows the theme at once, and `prefers-reduced-motion` the system's "Show animations" setting
  (`MotionSettings`) as it is when a page loads.
- The page's CSS animations and transitions run while that setting is on; `RunsAnimations = false` shows the end of each at once,
  as a capture needs.
- Filters, masks, blend modes and backdrop filters are Direct2D effects on pictures of the visible part of an element, made
  anew in every frame it is painted in. A frame gives them 256 million pixels in all and 48 million at one time; the
  elements past that, and all on a target without effects, show unfiltered.
- `Source`, `LoadHtml` and the other members belong to the UI thread.

What looks or acts differently from Chrome on Windows:

- The live text box of the focused field follows it through scrolls, zooms, resizes and layouts with its caret, undo and
  composition, and hides while the field's box is not wholly in view or is covered: no caret shows then, where Chrome shows
  one in the part that is. It comes back with the field, and typing brings the field into view.
- While a wrapped text area is edited its lines can break elsewhere, because Windows' own text box measures them.
- `backdrop-filter: blur()` repeats the pixels at the element's edge where Chrome mirrors what is inside it, and filters all
  that is under the element, where Chrome stops at the nearest ancestor with an effect of its own.
- A blur in a transform that stretches one axis more than the other is as wide on both.
- Undo in a text field takes back one step, and none once its live text box has closed; there is no redo.
- A right click in the focused text field opens the live text box's own menu, and the page hears nothing of it: no
  `mousedown`, `mouseup` or `contextmenu`. A double click there selects up to the next white space, where Chrome stops at
  punctuation too.
- The live text box does not show `text-shadow`, `word-spacing`, `text-transform: capitalize`, a negative `text-indent`,
  `letter-spacing` in text with right-to-left letters, or a capital that is two letters (`ß`) or the page's language's own (a
  Turkish `i`). That of a text area shows no `letter-spacing`, `text-transform` or `text-indent` at all.
- In a one-line field the Up and Down keys move the caret by a character, not to the start or the end.
- A character the first font lacks does not come from the page's next one: a symbol or a punctuation mark comes from Times New
  Roman, Chrome's standard font, and where that lacks it too, as any letter, from the system's fallback fonts. A line of
  `line-height: normal` stays as high as the first font makes it. Each character is looked up by itself, so a symbol beside
  other symbols, or a mark beside Japanese or Chinese text, can be in another font (a larger ⌘ or ①), where Chrome takes the font
  it found for the first of them. A Chinese character has one national form whatever `lang` says.
- `system-ui` is always Segoe UI, where Chrome takes the font of the system's menus.
- Text over 1,024 px is not drawn, and a double click selects a word without the space after it.
- Text is smoothed in grey, where Chrome uses ClearType's coloured edges.
- Bold text in a light family such as `Segoe UI Light` takes the family's real bold, where Chrome thickens the light letters,
  so it is a little wider.
- A missing image keeps its box and shows its `alt` text on one line inside it, and has no size without `width` and `height`;
  Chrome puts an icon and the text into the line instead.

`samples/Darkraise.WebViewer` is a viewer around it (`darkraise-webview PAGE.html`).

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
