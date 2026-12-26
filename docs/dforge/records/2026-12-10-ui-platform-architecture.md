# UI platform architecture record

**Requirement:** R2 of `docs/dforge/specs/2026-12-06-framework-improvement-design.md` (M1 register row 2).
**Status: approved by the owner on 2026-12-10** (rulings in §7). It binds every epic of M3 and M6 to M11; an epic that needs
a contract changed amends this record in its own spec, and the owner approves the amendment.
**Measured at** `98e164d71` (branch `auto/architecture-record`, master `03df0f177` merged in). Counts below are
`rg` counts of `src/Darkraise.Win32UI` at that commit; R5's ratchet replaces them with a test.

## 1. Layers

Three layers, each depending only on the one above it in this list:

1. **Portable UI.** Controls, layout, builders, binding, MVVM, forms, theming tokens, input routing, focus, hit
   testing, in-window drag (`DragSession`), the managed text editing model, the semantic tree and the scene recorder.
   No native import, no window handle, no Direct2D or DirectWrite type, no screen coordinate. It talks to the
   layer below only through the contracts of §3.
2. **Platform contracts.** Interfaces and plain data types (§3), sized by the strictest platform: a contract offers
   only what Wayland, AppKit and Win32 can all provide, plus capability queries for what one of them cannot.
3. **Backends.** One implementation of each contract per platform (§4). A backend never calls into a control: it
   receives a scene, a popup request or a text query and returns data or events.

Two parts of the assembly are outside this layering and keep their own seams: the **Automation** module (R28, §5) and
the **image engine's Windows half** in `Imaging/` (media programme, §5).

## 2. Rules

- **No control owns a window.** `Control.CreateHandle`, `ControlWindow` and child `HWND`s go away (R22). A
  top-level `Window` and each popup hold a platform surface through the window or popup contract; every other
  control is a node in its window's tree.
- **Controls record; backends replay.** `IDrawingContext` stays the API controls draw with, and becomes a recorder
  into a scene (R11). Its signatures already carry no Direct2D type; only its comments and its one implementation
  (`Direct2DDrawingContext`) do. A backend replays scenes and never receives a control (R27).
- **No screen coordinates in portable code.** Positions are window-relative. A popup states an anchor rectangle
  in its parent's coordinates and a placement; the backend positions it (R23), because Wayland gives a client no
  global position.
- **Asynchronous where any platform is.** The clipboard read, drag and drop data and file dialogs return tasks,
  because Wayland and AppKit deliver them asynchronously.
- **Capabilities, not exceptions.** A contract a platform cannot honour (a tray icon, global screen capture)
  reports itself unsupported through a capability query; callers check it (R40, R46).
- **Images in the scene are core pixel buffers** (`Darkraise.Imaging.Pixels.PixelBuffer`), decoded through core's
  `CodecRegistry`; no backend decodes an image file.
- **Platform folders.** Native imports, Win32 constants and structs, and Direct2D and DirectWrite types live only in
  `src/Darkraise.Win32UI/Platform/Windows/` (new; `Core/NativeMethods.*.cs`, `NativeConstants`, `NativeStructs` and
  `Graphics/Direct2D/` move there), plus the folders of §5. R5's ratchet counts native references outside these
  folders; R29 brings the count to zero.
- **Names.** Contracts go in the namespace `Darkraise.Win32UI.Platform` and keep it until M7 splits the assembly
  (R30); M7 renames them with everything else.

## 3. Contracts

Each row names the contract, what it covers, the strictest platform's constraint that shaped it, what it replaces
today, and the requirement and milestone that build it. Interface names are proposals; each epic's spec fixes the
signatures.

| Contract | Covers | Shaped by | Replaces today | Req. |
|---|---|---|---|---|
| **Window** (`IPlatformWindow`, `IWindowEvents`) | create, size, show, minimise and maximise state, title, icon (pixel buffer), close request, scale factor, client-side title bar regions; pointer, wheel, keyboard and focus events in; pointer capture; cursor shape | Wayland: no global position, client-side decorations, cursor set per pointer focus | `NativeWindow`, `WindowClass`, `ControlWindow`, `MessageLoop` window procedure work and the 3,142-line `Window.cs`'s native half; `Control.CreateHandle` and child windows in 8 files (`Control`, `ContainerControl`, `ScrollViewer`, `TextBox`, `NotificationBanner`, `TrayIcon`, `SessionEndWindow`, `MessageLoop`); capture calls in 10 files; `SetCursor`/`LoadCursorW`/`GetCursorPos` in 18; `DwmSafe`; `DpiUtil` | R22, R26 (cursors); M6 |
| **Popup** (`IPopupHost`) | open a popup surface from a parent window with an anchor rectangle, side, alignment, flip and slide rules, offset; optional grab (dismiss on outside press); keyboard focus or not; screen-corner placement as a capability, answered with the owner window's corner where the platform has no screen position (§7 ruling 1); the backend reports the placement it chose and later repositions | Wayland `xdg_positioner`: anchored, compositor-placed, no global coordinates | layered popup windows of `Popover` (1,886 lines), `MenuPopup` (1,412) and `NotificationBanner` (804); `PopoverPositioner`, `ScreenArea`, `PopupCaptureArbiter`, `PopupChrome`, the scale-volatile popup interfaces; screen-coordinate calls (`ClientToScreen`, `ScreenToClient`, `MonitorFromPoint`) in 9 files | R23; M6 |
| **Text** (`ITextSystem`: font catalog, shaped layout) | resolve and list font families; shape and lay out a run or paragraph with wrapping; measure; hit-test a point; caret and selection rectangles; hand glyph runs to the scene | DirectWrite, Core Text and the managed backend share one model: a layout object queried after shaping | `DWriteTextMeasurer.Instance`, reached through `ThemeRenderer.MeasureText` (109 call sites) and other measure calls in 65 control files; direct DirectWrite use in `CodeDisplay`, `Menu`, `TextBox`, `Textarea`, `MeasuringDrawingContext`, `ThemeRenderer`; `FontRegistry`; `DirectWriteShaper`; `IShapedTextContext` | R24, R33; M6, M7 |
| **Input method** (`ITextInputClient` served by the window) | enable for the focused editor; composition start, update, commit; caret and candidate rectangle; surrounding text and selection | Wayland `text-input-v3` needs surrounding text; AppKit `NSTextInputClient` asks for ranges | `Imm*` calls in `TextBox.Ime.cs` and `Window.TextInput.cs`; `TextCompositionHost`; the native `EDIT` control inside `TextBox` and `Textarea` (`CreateWindowExW("EDIT")`, `EM_*` messages), which the managed editing model replaces | R25; M6 |
| **Render** (`ISceneRenderer`, `IRenderSurface`) | replay a scene into a window or popup surface or an offscreen pixel buffer; damage rectangles; present; device loss | Vulkan and Metal: batched, retained resources, no callbacks into the UI | Direct2D contexts, render targets or the factory reached directly from `Window`, `Popover`, `MenuPopup`, `NotificationBanner`, `CustomCursor`, `DarkraiseApplication`, `RetainedBitmap`, `OffscreenRenderer` and `ControlRasterizer`; `PopupRenderTargetResizer`; GDI use (device contexts, DIB sections, `BeginPaint`) in 9 files; `ImageDecoder` (GDI+), replaced by core codecs | R11, R27, R51; M3, M6, M11 |
| **Dispatcher** (core `IUIDispatcher` plus timers and frame clock) | post to the UI thread; one-shot and repeating timers; a frame callback at the display's rate; a nested run loop for modal dialogs; quit | AppKit and Wayland own the run loop; the application runs inside it | `Win32UIDispatcher`, `Win32UISynchronizationContext`; `SetTimer`/`KillTimer` in 11 files; `FrameScheduler`'s timer; the nested `GetMessage` loop of `DialogModalHost` | R26; M6 |
| **Clipboard** (`IClipboard`) | text, files, images and custom formats; asynchronous read; change notice | Wayland: readable only with focus, asynchronously | User32 clipboard calls in `CodeClipboard`; `TextBox` and `CodeDisplay` calling the Automation module's `Clipboard` | R26; M6 |
| **Drag and drop between applications** (`IDragSource`, `IExternalDropTarget`) | files, text and images dropped in or dragged out; effects; asynchronous data | Wayland data devices: data offered by type, read asynchronously | `OleDropTarget`, `OleInterfaces`, `HDropReader`, `DropTargetStateMachine`, the OLE registration in `Window`; in-window `DragSession` and `IDropTarget` stay portable | R26; M6 |
| **System settings** (`ISystemSettings`) | light or dark preference, accent colour, reduced motion, double-click time, drag threshold, caret blink rate, text scale; change events | Linux reads them from the desktop portal's `Settings` interface over D-Bus; AppKit from `NSApplication` appearance | the registry read of `AppsUseLightTheme` in `ThemeManager`; `MotionSettings`; `SystemDragThreshold`; `SetPreferredAppMode` in `DarkraiseApplication`; `SystemParametersInfo` | R26; M6 |
| **Screens** (`IScreenInfo`) | the outputs a window is on: scale factor, refresh rate, work area where the platform reports one | Wayland: no global layout, only the outputs a surface entered | `ScreenArea`, `MonitorFromPoint`, `GetSystemMetricsForDpi`, `GetDpiForWindow` | R26; M6 |
| **Status icon** (`IStatusIcon`, capability-checked) | icon (pixel buffer), tooltip, click and menu | Linux has no tray protocol in Wayland; the StatusNotifierItem convention runs over D-Bus; macOS has the menu bar extra | `TrayIcon` (`Shell_NotifyIcon`, its own hidden window); `HIconFactory` and `DibConverter`, which also serve window icons and `CustomCursor` | R26; M6 |
| **Application lifetime** (`IApplicationLifetime`) | start, quit, session end or logoff notice, single instance with argument forwarding | AppKit's `applicationShouldTerminate`; Wayland has no session-end message | `SessionEndWindow`; the `MessageLoop` quit path; `SingleInstanceGuard` and `ArgumentChannel` stay portable (named pipes with `CurrentUserOnly` work on all three) | R26; M6 |
| **Accessibility** (semantic tree in portable UI; `IAccessibilityAdapter` per platform) | role, name, state, bounds and actions per control; tree change events | the three adapters (UI Automation, AT-SPI, NSAccessibility) all pull from a tree; none can be fed by drawing | nothing: the controls expose no semantics today (`NativeMethods.Oleacc` is the Automation module's client side) | R47 to R50; M10 |

## 4. Backends

At most three per platform (spec §7), plus the accessibility adapter:

| Platform | Window, popup, input method, services | Renderer | Text | Accessibility |
|---|---|---|---|---|
| Windows | Win32 (`Platform/Windows`) | Direct2D; the software renderer for tests and as fallback | DirectWrite | UI Automation |
| Linux | Wayland with xkbcommon; D-Bus through a managed client (§7 ruling 4) for the settings portal and AT-SPI | software renderer, then Vulkan | managed (R33) | AT-SPI |
| macOS | AppKit | software renderer, then Metal | Core Text or managed | NSAccessibility |

The software renderer is the reference: same pixels on every system, and the one headless tests use (R32, R34).
The managed text backend is built over the media programme's fonts and shaping, which this programme does not
change (spec §5).

## 5. Outside the layering

- **Automation and AutomationApp** drive other applications (windows, elements, input, screen, OCR, triggers). They
  are a client of the operating system, not part of the UI's platform. R28 gives them portable contracts of their
  own with the Windows implementation behind them, reusing the internal seams that exist (`IElementBackend`,
  `ITopLevelWindows`). Until then `Automation/` and `AutomationApp/` count as platform folders for R5.
- **`Imaging/`** (WIC codecs, DirectWrite text for the engine) is the image engine's Windows half, owned by the media
  programme. It implements core's `ITextBackend` and `IFontCatalog`, which are the engine's seams, not the UI text
  contract: those lay out text layers for documents, and changing them is the media programme's. It counts as a
  platform folder for R5.
- **`Diagnostics/CrashDump`** and **`Git/WindowsJobContainment`, `WindowsProcessLauncher`** are Windows
  implementations of process-level services (minidumps, `IGitProcessContainment`, `IGitProcessLauncher`). They move
  to `Platform/Windows/` with the rest; they are not UI contracts.

## 6. Order

M3 builds the scene and its recorder behind the existing Direct2D backend (R11, R12), so the render contract exists
before any other. M6 then introduces the remaining contracts on Windows only, one epic per row of §3 in the order of
the spec's epic list, with the demo's captures unchanged and R5's count falling to zero (R29). M7 splits the
assembly and adds the software renderer and managed text; M8, M9, M10 and M11 implement the other platforms,
accessibility and the GPU renderers against these contracts.

## 7. Owner rulings

The owner approved this record on 2026-12-10 and took the recommendation on each of the five questions it raised.

1. **Screen-corner placement is a capability of the popup contract.** `NotificationBanner` is the one screen-scoped
   surface (a top-level popup at the screen's bottom-right corner); `Toast` already anchors to a corner of its owner
   window. Windows and macOS honour screen-corner placement; Wayland, which places no surface at a screen position,
   answers it with the owner window's corner. Existing apps keep their behaviour on Windows. Rejected: anchoring the
   banner to its window on every platform.
2. **The UI text contract is separate from the engine's `ITextBackend` and `IFontCatalog`** (§5). Those belong to the
   media programme and lay out document text layers; the managed UI text backend may share fonts and shaping code
   underneath them.
3. **Cursors belong to the window contract**, because Wayland sets the cursor per pointer focus surface. R26 is met:
   cursors are reached only through a contract. Rejected: a separate cursor service.
4. **Linux reaches the desktop through a managed D-Bus client** over the session bus's Unix socket, in the Linux
   backend: the settings portal (R38), AT-SPI (R49) and a StatusNotifierItem status icon all live on the session
   bus, and the client bundles nothing, so the spec's §5 rule holds. Rejected: `libdbus` or `sd-bus` through
   P/Invoke. Until the client exists, the Linux status icon reports unsupported.
5. **The platform folders are `Platform/Windows/`, `Automation/`, `AutomationApp/` and `Imaging/`** (§2, §5). R5's
   ratchet counts native references everywhere else in `src/Darkraise.Win32UI`.
   2026-12-23: `AutomationApp/` was deleted by the owner's word of 2026-12-22, so the platform folders are three:
   `Platform/Windows/`, `Automation/` and `Imaging/`.
