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
- **Serial ports, Pageant and stored secrets** — the Windows half of the Remote module of `Darkraise`: a COM port as a
  terminal, PuTTY's agent for SSH logins, and passwords and passphrases in the user's Credential Manager
  (`Darkraise.Win32UI.Remote`).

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

## Words for a screen reader

`Announce` has a screen reader say a text where the focus does not move, as for a choice in a list below a text box. `Banner` and
`Toast` say theirs when they appear, and a `ListBox` that has the focus says the row chosen:

```csharp
searchBox.Announce(suggestions[chosen], interrupts: true);
```

`Window.HasOpenOverlay` says whether a menu, a popover or a dialog has the keys, for a `PreviewKeyDown` listener that acts on
Escape or on plain keys. A right click or the Menu key opens the `ContextMenu` of a `Button`, and `ContextMenu.Opening` is where
a menu is filled whose items depend on the moment.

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

## Image engine on Windows

```csharp
var engine = EngineRuntime.Create(new EngineOptions().UseWindowsImaging());
```

The image engine is in `Darkraise` and needs nothing from Windows. `UseWindowsImaging()` gives it what Windows does
better or what a user of Windows expects, and leaves alone what the host has set itself:

- **Text** is set and drawn with DirectWrite (`WindowsImaging.Text`), and fonts are found as Windows finds them
  (`WindowsImaging.Fonts`). Without it, `EngineOptions.UsePortableText()` sets text the same way on every system.
- **Codecs** of the Windows Imaging Component stand behind the framework's own (`AddWindowsCodecs()`). The framework
  reads and writes JPEG, GIF and TIFF itself, so none of them is used unless the host prefers it:

```csharp
CodecRegistry codecs = CodecRegistry
    .CreateDefault()
    .ToBuilder()
    .Add(new WicJpegCodec(), CodecPriority.Default + 1)
    .Build();
```

`WindowsCodecStore.Query()` says whether Windows itself can read HEIF and AVIF pictures and which extension of the
Microsoft Store is missing. The framework's codecs need none of them.

## Web pages

```csharp
WebView web = View.WebView().Source(path).AutoReload().OnNavigationRequested((_, e) => links.Add(e.Location)).Build();
web.Loaded += (_, _) =>
{
    foreach (PageReportItem item in web.Report.Items)
        issues.Add($"{item.Kind}: {item.Message}");
};
```

**`WebView`** shows an HTML page, a local one or, given a `Network`, one of the web, through the portable renderer of `Darkraise` (`Darkraise.Css`, `Darkraise.Layout`,
`Darkraise.Scripting`, `Darkraise.Web`), painted with Direct2D and measured with DirectWrite: HTML, a declared subset of
CSS with flexbox, grid and tables, images (SVG through `Direct2DSvgRasterizer`), selection and copy, focus and keys, the
drawn form controls, zoom, the page's scripts and modules with the DOM of `src/Darkraise/Web/README.md`, and the pages in its frames.

- It reads local files and `data:` URIs only, never a UNC share or a device, and no network unless `Network` is set. What it blocked, missed or does
  not support is in `Report`; nothing fails silently.
- A link, a form or a script that leaves the page raises `NavigationRequested` and opens nothing by itself: check `Location`
  before opening it, and give `Navigation` to `Navigate` to go there in the view. A `#fragment` link scrolls in the page, as `ScrollToFragment` does.
- `Loaded` comes when the page is shown. A page of the web still reads files then: `IsComplete` and `Completed` tell when they
  are there, `Progress` goes on until then, and `IsBusy` counts it in, for captures. Escape that the page leaves ends the rest.
- `Navigate(WebNavigation)` goes to an address. `Address`, `Progress` with `ProgressChanged`, `StopLoading`, and `GoBack`,
  `GoForward`, `Go(by)`, `CanGoBack`, `CanGoForward`, `History` and `HistoryChanged` are what a browser's window needs; the
  history has local files and markup too, and `Source` follows it. An address that gives a file raises `DownloadRequested`
  with the open answer, which the listener saves and disposes, while the page stays. The user is asked before a form is sent
  again. `Reload` asks a web server whether the kept page still holds.
- `IsLoading` says whether a load is under way, `HasStopped` whether the page gave its scripts up, and `ReadIconAsync` reads the
  site's icon as the bytes of a picture. `HoveredLink` is the address under the pointer, and `ContextMenuRequested` asks the host
  for a menu, with the link it was opened on, which `OpenLink` follows as it was then. `InBackground` of `NavigationRequested` tells a link the user opened beside the page
  from a window the page asked for.
- A link with `download` to bytes of the page's own (`blob:`, `data:`) saves them, for a click or a key press only and one file
  for each. With a listener they come to `DownloadRequested` as any file does (`IsMadeByPage`, and `IsOfUser` when the user
  clicked the link itself). Without one the view shows the system's save dialog, with the page's suggestion made a safe name, writes the file
  beside its place, marks it as from the web and renames it, and tells the user when that fails. The dialog opens once
  Enter and Space are up, so that a key held down does not answer it, and not at all if one stays down for three seconds. The page never learns the path or what came of it.
- An `iframe` of a page with a `Network` shows a page of its own and has the keys, the pointer, the live text box, find and the
  context menu as the page around it. What it may do is less (`src/Darkraise/Web/README.md`, "Frames"): it leads the view
  elsewhere, opens a window or saves a file only after a click or key press in it. A frame is drawn with the page, and is no
  control of its own.
- Scripts run in the page's own engine under time and memory limits, on the UI thread; `RunsScripts = false` leaves them out.
  Their errors are in `Report`, and `ReportChanged` tells of one that comes after `Loaded`, four times a second at most.
  `TitleChanged` tells when a script changed `Title` after `Loaded`.
- A page's `alert`, `confirm` and `prompt` show dialogs titled "Message from the page", or as `MessageCaption` words it, once Enter and Space are up; while one stays down they are
  cancelled. So they are while the view is hidden, or when `MessageCaption` gives null because the user does not see the page. `window.open` raises `NavigationRequested`
  with `NewWindow`, and `window.print` raises `PrintRequested`; the view opens and prints nothing itself.
  Their timers run by themselves: the view takes frame ticks only for what is due within 50 ms, and sleeps otherwise.
- The page hears every key before the view acts on it, a letter, a lone modifier and a release included, and a script can
  refuse one, Ctrl+C and the zoom keys too. It does not hear a key held with Alt (but for Alt+Down), a key an input method
  takes, or a shortcut the window's `PreviewKeyDown` claims.
- Ctrl+F or F3 opens a find bar in the page's top right corner (`ShowFindBar`, which can take the text, and
  `CloseFindBar`): it highlights every match in the page and its frames, F3
  and Enter go to the next one, with Shift to the one before, and Escape closes it. `UsesFindBar = false` leaves the keys to
  the host.
- The `title` of what the pointer rests on, or an SVG element's `title` child, shows in a `Tooltip`; the live text box of a
  focused field shows none.
- The focused text field gets a live text box over it, for the caret, the selection and input methods; with
  `UsesLiveEditor = false`, as for a capture, the page draws the field and takes what is typed itself.
- `AutoReload` loads the page again 200 ms after its file, or a local style sheet, script or image it read, changes, with
  the scroll position kept; where the folder was replaced or its drive tells of no changes, up to a second later. A file
  that is written without a pause loads the page about once a second. `LoadFailed` says why a page could not be read, for a
  web page with its `NetworkFailure`, `Status` and `Address`; the view then shows no page.
- `prefers-color-scheme` follows the theme at once, and `prefers-reduced-motion` the system's "Show animations" setting
  (`MotionSettings`) as it is when a page loads.
- The page's CSS animations and transitions run while that setting is on; `RunsAnimations = false` shows the end of each at once,
  as a capture needs.
- Text in a font that the page brings along is filled from the font's outlines, at the place of each glyph to the part of a pixel
  and without hinting; neither DirectWrite nor GDI gets the file. The shapes of up to
  eight million points and 128 MB of pictures (colour glyphs, shadows) are kept for the next frame, and a frame shows no more of
  them. It takes at most a second to make new ones; text past that comes with the next frames.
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
- The live text box shows a field whose font the page brings along in the font of the system that stands in for it, since a font
  file of a page is never given to Windows.
- In a one-line field the Up and Down keys move the caret by a character, not to the start or the end.
- Of fonts of the system, a character the first font lacks does not come from the page's next one: a symbol or a punctuation mark comes from Times New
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

## Serial ports

```csharp
var options = new SerialTerminalOptions(portName) { BaudRate = 115_200 };
await using SerialTerminal terminal = await SerialTerminal.OpenAsync(options, cancellationToken);
try
{
    // Many a console shows its prompt only when a key is pressed.
    await terminal.WriteAsync("\r"u8.ToArray(), cancellationToken);
    byte[] buffer = new byte[4096];
    while (true)
    {
        int read = await terminal.ReadAsync(buffer, cancellationToken);
        await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
    }
}
catch (RemoteConnectionException e)
{
    // The adapter was pulled out. Once it is back, the same name opens a new terminal.
    ShowWarning(e.Message);
}
```

**`SerialTerminal`** is a serial port as an `ITerminalChannel`, the contract of the Remote module of `Darkraise`: what
shows an SSH shell shows the console of a router or a board too. `portName` is one of the names that
`SerialTerminal.GetPortNames()` gives, `COM3` say, and `output` is any `Stream`. The list is empty when there is no
port, and also when Windows does not let the program look. The types are in the namespace `Darkraise.Win32UI.Remote`.
`samples/Darkraise.Remote.WindowsSample` is a console program over this section and the next two.

- **A port is opened, not connected.** Nobody answers, and nothing says whether a device is there. A failed open is a
  `RemoteConnectionException`. It is transient when the same call may succeed later: the port is open already, here or in
  another program, or it is not there now, as after a pull-out or while a board with USB of its own restarts. So an
  application that waits for its adapter tries again while `IsTransient`, with a pause between, and gives up by a limit
  of its own, because a mistyped name looks the same. It is not transient when the driver refuses the settings or the
  name is that of no serial port. The open has no time limit of its own, so pass a token that ends.
- **To open a port may restart the board behind it.** The lines DTR and RTS are raised, because most devices want that
  before they talk, and some boards, the Arduino Uno among them, take a rising DTR for a reset: what they were doing
  is lost. `DtrActive = false` in the options lowers the line as soon as the port is open, and `SetDtrAsync` raises it
  later. That is no promise: the driver may raise it at the open itself, and the board then restarts all the same.
- **An ESP32 and boards like it need both lines false.** Their reset hangs on DTR and RTS together, and RTS raised while
  DTR is low holds them in reset. `DtrActive = false` alone does just that, and the console stays dead: set
  `RtsActive = false` too.
- **`ReadAsync` never returns 0,** because a line has no orderly end. The loop above ends when the port is lost, when
  the token is cancelled or when the terminal is disposed. A loss shows within a few seconds, whether or not anyone
  reads: what was received before it is read first, and then every call throws the same `RemoteConnectionException`.
  The terminal does not open the port again by itself: await `Completion`, and then open the name again.
- **A driver that hangs hides a loss.** When it does not come back from a read or from the question whether the port is
  still there, a waiting call learns of the loss only when the terminal is disposed, which takes two seconds at most.
  Writes go on meanwhile. So an application that needs an answer by some time sets a limit of its own.
- **What was read is cleared** in the memory that the terminal shares with the rest of the program, because a console may
  show a password. The bytes in your own buffer are yours to clear.
- **What nobody reads is kept up to 1 MiB.** After that the flow control holds the device. Without flow control, the
  default, what comes in then is lost, and the `Logger` of the options gets a warning when the driver reports it.
- **`WriteAsync` ends when the driver has the bytes,** which is before the device has them. Disposing the terminal right
  behind it can cut off the last ones without an error, so wait for the device's answer first. A terminal over Telnet or
  TCP gives what was written a second to leave; this one cannot know when the line has it. After a cancelled write the
  device may have a part of the bytes.
- **`SendBreakAsync` returns false** when the device has no break, as with some USB adapters, and the terminal goes
  on. A break and a change of DTR or RTS do not wait for a write that the flow control holds. A resize does nothing,
  because a line carries no size.

## Pageant

```csharp
// One object for the login and for every terminal that forwards the agent.
var pageant = new PageantConnector();
options.Authentication =
[
    // The agent of OpenSSH, which comes with Windows, and then Pageant. One that does not run is passed over.
    new SshAgentAuthentication(),
    new SshAgentAuthentication(pageant),
];

// Whoever controls the server can sign with the keys while the terminal is open, so only for one that you trust so far.
var terminal = new SshShellOptions { ForwardAgent = pageant };
```

**`PageantConnector`** is the way to Pageant, PuTTY's SSH agent, and to the programs that stand in for it, such as
gpg-agent with its option `enable-putty-support`. `options` is the `SshConnectionOptions` of a login over SSH, which
the [README of the Remote
module](https://github.com/darkraise/darkraise-framework/blob/master/src/Darkraise/Remote/README.md) describes. The
connector is in the namespace `Darkraise.Win32UI.Remote`.

- **What is checked:** only a pipe that belongs to the user of this program is asked, and only a window whose program
  runs as that user. That keeps other users of the computer out and nothing else: any program of the same user can
  stand in for Pageant.
- Pageant is looked for anew at each connect: its named pipe first, which it has since version 0.75, then its window,
  which every version has.
- **Over the window, one request of this program at a time.** Pageant answers none while it asks its user for a
  passphrase, and the question stays on the screen when the login that caused it is cancelled. Until it is answered, or
  for ten minutes, every other request over the window fails at once with `Pageant still waits for its user.`, and a
  login goes on with its next method. Where Pageant is the only method, the login fails with an
  `SshAuthenticationException`, which is not transient, so an `SshReconnectingConnection` stops: connect again once the
  question is answered. A request whose caller has left counts as such a question until Pageant has answered it, also a
  short one, and a server that Pageant is forwarded to can bring that about again and again.
- **One object for a connection.** Terminals and commands that are open at once have to forward the same connector
  object, and another one is an `InvalidOperationException`. One object also serves the jump hosts, every reconnect and
  any number of connections.
- **Two agents beside each other:** either may be missing. The agent service of Windows is off unless somebody has
  switched it on, and a login then goes on after a quarter of a second; `WhyNotTried` of the attempt says why. When both
  hold the same key and the first one declines to sign, the second is not asked for that key.
- **The question may open behind other windows,** and nobody tells the application of it, while the server's own limit
  for a login goes on. An application that waits long for a login with Pageant can say so to its user.
- gpg-agent's window takes 16,384 bytes for a message. A longer one, as a login with a large certificate may need, is not
  answered.
- A server counts each key that it refuses, and OpenSSH closes the connection after six by default. Two agents may
  hold more: `OnlyKeys` of `SshAgentAuthentication` names the keys to offer.

**With a host from `ssh_config`,** resolved by an `SshHostResolver` of the Remote module, the application adds the
connector to what the files say:

```csharp
SshResolvedHost host = await resolver.ResolveAsync("web", cancellationToken);
foreach (SshConnectionOptions one in host.JumpHosts.Append(host.Options))
{
    one.Authentication = [new SshAgentAuthentication(pageant), .. one.Authentication];
}

// Only where the files forward an agent at all.
host.ShellOptions.ForwardAgent = host.ShellOptions.ForwardAgent is null ? null : pageant;
```

This offers every key of Pageant, also where the files say `IdentitiesOnly yes`; `OnlyKeys` narrows it. A command that is
run without a terminal takes its agent from `host.CommandOptions`.

**Without the application's help,** `pageant.exe --openssh-config FILE` writes the `IdentityAgent` line that names its
pipe, for an `Include` in the user's file. The Remote module reads that line as `ssh` does. A file that is not there is no
error, and Pageant empties its own when it ends. Two things to know:

- **Nobody checks who owns that pipe,** as Windows' own `ssh.exe` does not. On a computer with other users one of them can
  stand in for a Pageant that does not run, and learn which hosts and users are logged in to; it gets no key.
  `PageantConnector` is the way that checks.
- Pageant writes the file in the code page of Windows and the module reads UTF-8. When the user's name is not ASCII, the
  resolver reports that line by its file and number, and does not go on. `PageantConnector` is the way there too.

## Secret storage

```csharp
await store.SetAsync("id_ed25519", passphrase, cancellationToken);

foreach (string name in await store.GetNamesAsync(cancellationToken))
{
    // Another program of the user may have written this one.
    ShowEntry(RemoteText.Escape(name, 512));
}

// Null when the entry is gone, for the user can remove it at any time. Then ask for the passphrase again.
using RemoteSecret? kept = await store.GetAsync("id_ed25519", cancellationToken);

bool isRemoved = await store.RemoveAsync("id_ed25519", cancellationToken);
```

`var store = new WindowsSecretStore("Example");` makes the store of an application, and `passphrase` is a
`RemoteSecret` that the user has typed. **`WindowsSecretStore`** is an `IRemoteSecretStore` of the Remote module over
the Credential Manager of the Windows user: the entry above is the generic credential `Example/id_ed25519`, which the
user finds in the Control Panel under Credential Manager. Tell the user to delete it there and to change it in the
application: the store gives the bytes of an entry as they are, and the editor there may write a text as UTF-16, which
is then a wrong passphrase. Names that differ only in case are one name, and an application of the same name has the
same entries. The name of an application has 1 to 64 characters, and that of a secret 1 to 512. Neither has
a control character, `*`, `?` or `:target=`, by which Windows marks names of its own, and an application has no `/`
either. Nothing in the module calls a store: the section Keeping secrets of the [README of the Remote
module](https://github.com/darkraise/darkraise-framework/blob/master/src/Darkraise/Remote/README.md) shows a login
that does. The type is in the namespace `Darkraise.Win32UI.Remote`.

It keeps a secret out of the application's own files. It does not promise:

- **Protection from other programs of the same user, or from an administrator.** They can read and write every entry.
  So a name that `GetNamesAsync` returns may have been written by another program: pass it through `RemoteText.Escape`
  before it is shown or logged.
- **That an entry survives.** The user removes it, an administrator resets the user's password, or Windows is
  installed anew. `GetAsync` then returns null, which is no error: ask the user.
- **Another computer.** An entry stays on the one where it was written.
- **A network logon,** such as an SSH session into Windows. It has no such store, and every call throws a
  `RemoteException`.
- **More than 2,560 bytes** (`MaxSecretLength`), the limit of Windows. So a private key stays a file, encrypted, and
  its passphrase goes here.

## Requirements

Targets `net11.0-windows` and requires Windows. Direct2D rendering needs a D3D-capable device; the framework falls back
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
