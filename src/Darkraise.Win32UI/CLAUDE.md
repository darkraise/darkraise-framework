# Darkraise.Win32UI

## Win32UI Contracts (the recurring bug classes)

- A visual-state property setter must invalidate: `Invalidate()` if paint-only, `InvalidateBoxStyle()` if it feeds `ComputeBoxStyle`, plus `RequestHostLayout()` if it changes the measured size. "Only re-renders on hover" means a setter is missing this.
- Hit-testing returns the deepest hit-visible control and does not bubble. Display-only children over an interactive parent get `IsHitTestVisible = false`.
- Theme changes reach HWND-owning controls only. A host that manually attaches a persistent visual-node subtree overrides `OnThemeChanged`: `base` first, then `RefreshThemeTree(hostedRoot)`.
- `StackPanel`/`Inline.Wrap` is a no-op; real wrapping is `WrapPanel` (`FlowLayout`).
- Explicit `Width`/`Height` beats a stretching parent (`HasExplicitWidth`/`HasExplicitHeight`).
- Assigning `Width` or `Height` is an authored size, laid out once before the next paint (no manual layout call); re-asserting the same value does nothing. Code that places a child arranges it (`ArrangeOverride`) and does not assign its size, since an assignment that changes costs one host pass.
- A control that changes its own desired size walks to the render host and calls `PerformLayout()` (an explicit `Width` or `Height` assignment needs no such call); `Invalidate()` only repaints.
- Boolean `BoxStyle` toggles use `InvalidateBoxStyle(animate: false)`.
- Overlay hover fill is one visible step above the actual host surface (`HostSurface` + `HoverStepFor`), never a hardcoded surface.
- Glyphs meant to be seen use `Foreground`/`Muted`/`.Base`, never `Border`/`Surface*`.
- Debug order: usage site (demo, consumer, bindings, explicit property overrides) → data → template/style → framework.

### Win32UI Framework (`Darkraise.Win32UI`)

Pure Win32/Direct2D desktop UI framework — zero WPF/WinForms dependencies, NativeAOT compatible (`IsAotCompatible`), `AllowUnsafeBlocks`.

- **Application/** - `DarkraiseApplication` (DI, ViewModel scanning, message loop, `Run(args)`/`RunAot(args)`, single instance with argument forwarding: `SingleInstance`, `ForwardArguments`, `OnArgumentsForwarded`), `ApplicationConfiguration`, `ApplicationBootstrapper`
- **Controls/** - 90+ controls (representative, not exhaustive): `Window`, `Button`, `Label`, `TextBox`, `CheckBox`, `RadioButton`, `ComboBox`, `ListBox`, `DataGrid`, `TreeView`, `Slider`, `ToggleSwitch`, `SegmentedControl`, `DatePicker`, `Calendar`, `Card`, `ProgressBar`, `Menu`, `ToolBar`, `ScrollViewer`, `Icon`, `Animate`, `Toast`, `Divider`, `ContextMenu`, plus `Sidebar`, `Popover`, `Tooltip`, `Drawer`/`Sheet`, `Dialog`/`AlertDialog`, `Accordion`, `Collapsible`, `Carousel`, `Panel`, `Alert`, `Banner`, `Avatar`, `Badge`, `ColorPicker`, `MultiSelect`, `TagsInput`, `RatingGroup`, `Steps`, `Resizable`, `Skeleton`, `Spinner`, `Chart`, `QrCode`, `WindowChrome`/`WindowTitleBar`, and **`CodeDisplay`** (a full syntax-highlighting code editor: completion, diagnostics, refactoring, multi-caret, folding, find/replace). Some controls live in subfolders, e.g. `TabControl` under `Controls/Tabs/` and `CodeDisplay`'s feature modules under `Controls/{CodeHighlighting,Completion,Diagnostics,Refactoring,Snippets,...}/`.
- **Builder/** - Fluent builder API via static `View` factory: `View.Button("OK")`, `View.Stack(Orientation.Vertical, ...)`, `View.Panel(...)`. Each control has a `*Builder` class
- **Layout/** - Layout managers: `StackLayout`, `DockLayout`, `GridLayout`, `FlowLayout`. Types: `Margin`, `Padding`, `Size`, `Rectangle`
- **Graphics/** - `IDrawingContext`, `ThemeRenderer`, `BoxStyle` (CSS-like box model), `BoxShadow`, `CornerRadius`, `Color`, `SvgPathParser`, `VisualTreeRenderer`, `TransitionEngine`, `FrameScheduler`. **Direct2D/**: COM interop for hardware-accelerated rendering (`D2DFactoryManager`, `Direct2DDrawingContext`, `D2DPathBuilder`, `DWriteTextMeasurer`)
- **Theming/** - `ThemeManager`, `ThemeTokens`, `SurfaceTokens`, `ColorSet`, `AccentColor`, `FontSize`, `AppTheme`, `ColorHelper`, `MotionSettings` (`Override` replaces the system's animation setting for the process)
- **Mvvm/** - `ViewBase<TViewModel>` (builds control tree via `BuildView`), `ViewLocator` (convention: `FooViewModel` → `FooView`), `DataTemplateBinder`
- **Binding/** - `BindingEngine`, `Binding`, `CollectionBinding`, `BindingExtensions`
- **Dialogs/** - `DialogService`, `MessageDialog`
- **Core/** - `MessageLoop`, `NativeWindow`, `WindowClass`, `InputRouter`, `HitTestEngine`, `FocusManager`, P/Invoke: every Win32 import of the assembly, Automation's included, in `NativeMethods.<Dll>.cs` (one entry point, one declaration; `InteropDeclarationTests` guards it), `NativeConstants`, `NativeStructs`
- **Input/** - `DragSession` (a drag from one control to another inside a window), `IDropTarget`, `DragData`, `DragEffects`; opting a control in: `docs/win32ui/extending-controls.md` section 6
- **Forms/** - Form-model infrastructure (`FormModel`) for structured form data
- **Registration/** - `Win32UIRegistration.AddWin32UI()`
- **Generators** (`Darkraise.Win32UI.Generators`) - Source generator project: `DruiGenerator` (`IIncrementalGenerator`) compiles `.drui` XML markup into Win32UI control trees (schema in `DruiSchema.xsd`)
- **Diagnostics/** - `CrashDump` (local minidumps: a self-dump runs a helper copy of the executable, which answers `CrashDump.HelperSwitch` through `TryRunHelper` first thing in `Main`; `TryWriteFor` dumps another process), `DumpKind`, `FrameTimings` (raised per painted frame by `Window.FrameTimed`: layout, record, paint and present time, counted only while the event has a subscriber). CS1591 is an error in this folder (its own `.editorconfig`).
- **Imaging/** - the engine's Windows half (WIC JPEG/TIFF/GIF codecs, DirectWrite text and fonts): `WindowsImaging`, `UseWindowsImaging()`, `AddWindowsCodecs()`, `WindowsCodecStore`, namespace `Darkraise.Win32UI.Imaging`; `Direct2DSvgRasterizer` (`ISvgRasterizer` through Direct2D, Windows 10 1703+).
- **Rendering/** - `Direct3DRenderer` (`IModelRenderer` on Direct3D 11, offscreen, agreeing with the software renderer within `models/direct3d`) and `ModelRenderers.CreateDefault()` (Direct3D when a device exists, else software), namespace `Darkraise.Win32UI.Rendering`.
- **Asset controls** (in `Controls/`, builders on `View`) - `ThumbnailGrid` (virtualised thumbnails through a loader), `ImageInspector`, `ModelView` (orbit camera, clips, skeleton), `ModelInspector` (a `TreeView` of a model), `WaveformView` (with `AudioPlayer`, WASAPI, in `Audio/`); README section "Asset controls" in `src/Darkraise.Win32UI/README.md`.
- **Controls/Web/** (namespace `Darkraise.Win32UI.Controls.Web`) - `WebView` over core's `WebPage`: Direct2D painting (`DisplayListPainter`), DirectWrite measuring (a run in a `TextRunContext` is given to DirectWrite behind a bidi override code, `DirectedText`), input (`WebKeys` names a key for the page, which hears every key first), the page's scripts and timers, the live field editor, `ReportChanged` and `AutoReload`; with a `Network` it goes to web addresses (`WebView.Navigation.cs`: `Navigate`, the history, progress, downloads), without one, the default, it stays offline; `Storage` takes the `WebStorage` that all views of a program share for `localStorage`, and `TemporaryFolder` the folder for the large files of web pages. Every load that `Source`, `LoadHtml` or `Reload` starts goes through `StartLoad`, every other through `Start`, and `CheckLoad` takes the result of both; README section "Web pages".
- **Audio/** - MP3 through Media Foundation's source reader (`MediaFoundationAudioDecoder`; imports in `NativeMethods.Mfplat.cs`/`.Mfreadwrite.cs`), `WithWindowsAudio()` on an `AudioDecoderRegistry`, DI `AddWindowsAudio()`, namespace `Darkraise.Win32UI.Audio`.
- **Remote/** - the Windows half of core's Remote module (namespace `Darkraise.Win32UI.Remote`): `SerialTerminal` (a COM port as an `ITerminalChannel`; `SerialTerminalOptions`, `SerialParity`, `SerialStopBits`, `SerialFlowControl`), `PageantConnector` (the `SshAgentConnector` for PuTTY's agent: its named pipe, then its window) and `WindowsSecretStore` (an `IRemoteSecretStore` over the user's Credential Manager, at most 2,560 bytes a secret). Of the module it names the root and `Ssh.Agent` alone. A file that names `NativeMethods` or a native struct is in `Platform/Windows/Remote/`, in the same namespace. The guards RG1 to RG8 read core alone, so gate 19's reviewer, `RemoteMarkingTests` and `RemoteSurfaceTests` hold this half to its rules. CS1591 is an error in this folder (its own `.editorconfig`). While you build, `tools/remote-check.sh --windows` is the check. README sections "Serial ports", "Pageant" and "Secret storage"; its tests are in `src/Darkraise/Remote/CLAUDE.md`, "Tests".
- **Automation/** - Low-level Windows automation primitives (zero deps):
  - `Elements/` - `UIElement`, `UIElementFinder`, `ElementRole`, `ElementState`
  - `Windows/` - `WindowHandle` (Find, properties, actions; an action that takes a token posts its request and returns a `WindowActionResult`, so a hung window cannot hold the caller), `WindowFinder`, `ChildWindowFinder`, `WildcardMatcher`
  - `Input/` - `Clipboard` (each call opens it with a message-only window of its own), `Keyboard`, `Mouse`, `InputBlocker`, `KeyCode`, `RegisteredHotkey`, `InputBlockedException` (thrown for input Windows does not take when `AutomationSettings.ThrowOnBlockedInput` is set)
  - `Screen/` - `ScreenCapture`, `ScreenInfo`, `ImageFinder` (`TemplateMatcher`: averages of pixel blocks rule positions out, and the rest are scored exactly, so it finds what scoring every position finds), `ImageData`, `PixelColor`, `ColorFinder`
  - `Screen/`, graphics capture - `CaptureOptions.GraphicsCapture` reads a window through Windows Graphics Capture by vtable slots (`GraphicsCaptureInterop`), also while it is covered; `WindowCaptures` keeps at most four captures open, one per window
  - `Capture/` - `WindowPicker`, `ElementPicker`, `RegionPicker` (`PickedRegion.Window`: the window under the region's middle), `PointPicker` over a full-screen snapshot
  - `Ocr/` - `OcrFinder`, `OcrText`, `OcrResult`, `OcrWord`; `IOcrEngine` with `WindowsOcrEngine` (Windows.Media.Ocr by vtable slots, `WindowsOcrInterop`; `OcrTiles` for large pictures) and `TesseractOcrEngine` (an installed one, by function pointers)
  - `Triggers/` - `TriggerManager`, `HotkeyTrigger`, `AutotextTrigger` (its `Scope` is followed; `AddAutotext` takes one that has it set), `MouseTrigger`, `WindowTrigger`, `WinEventHook`
  - `Dialog/` - `AutomationDialog` (MessageBox, input, file dialogs, color picker, font chooser)
  - `FileSystem/` - `FileSystemHelper`, `ShortcutFile`, `SpecialFolders`, `PathName`, `FileWatcher`
  - `Os/` - `RegistryHelper`, `Sound`, `Computer`, `OsVersion`, `UacInfo`, `Osd`, `PopupMenu`
  - `Process/` - `ProcessHelper`, `ProcessLauncher` (`ProcessOutput.StartError`), `ConsoleProgram` (runs a console program without a window, within `ConsoleLimits`, and returns its output as bytes), `ProcessMemory`
  - `Types/` - `AutoPoint`, `AutoRect`, `Coord`
  - `AutomationSettings`, `AutomationWait`, `Timer`, `PerfTimer`

## Namespaces

Win32UI root namespace: `Darkraise.Win32UI`. Key sub-namespaces: `Application`, `Controls`, `Builder`, `Layout`, `Graphics` (`.Direct2D`), `Theming`, `Mvvm`, `Binding`, `Dialogs`, `Core`, `Input`, `Registration`, `Audio`, `Imaging`, `Rendering`, `Remote`, `Automation` (+sub), `Diagnostics`.
