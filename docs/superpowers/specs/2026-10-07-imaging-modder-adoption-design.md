# Imaging step 3 — a second host: the framework's seams, and the modder's adoption

**Written 2026-10-07**, from a read of darkraise-framework at `d1caf5db` (`master`), darkfoto at `db72bad4` (`main`)
and darkraise-modder at `59695eac` (`master`). Designed in conversation with the owner, who approved every section
before this draft was written.

**Revised the same day, after an adversarial review** (Fable) that checked every claim against the three
repositories. It found six majors, eleven minors and four nits. Four needed the owner: the save callback is
synchronous and the modder asks its questions before saving (D-MA10), each workspace takes its own document registry
(D-MA9), the panel toggles join the editor's menus (D-MA11), and develop presets become optional (D-MA12). §13
records the rest.

**Why.** Step 3 of the imaging programme (register `docs/superpowers/registers/2026-10-05-imaging-programme.md`,
row 3; engine spec §0): darkraise-modder replaces its single-layer E6 image editor with the embedded
`Darkraise.Imaging.Editor`, so a modder user gets layers, adjustments, text, selections and the rest of darkfoto's
editor on GI and TEX textures.

**How the work is split (owner's ruling, D-MA8).** This machine develops the framework and darkfoto only. **Part A**
is phase 3a: the framework seams a second host needs, with darkfoto's small follow-on changes. It is planned and
executed in this repository. **Part B** is phases 3b and 3c: the modder's adoption and E6's removal. It is a hand-off,
planned and executed later in a session of the modder repository, against a framework that already has Part A. Part
B's design is approved; its details belong to that session's plan.

**Words.** A *workspace* is an `ImageEditorWorkspace`, the editor's control tree. `IEditorDocuments.Workspaces` is a
list of `EditorDocument`s and is called "the registry's documents" below to keep the two apart.

## 1. What is there

### 1.1 The codec seam

- `IImageCodecPlugin` (`src/Darkraise.Imaging/Formats/IImageCodecPlugin.cs:11-24`) is decode-only: `Format`,
  `Extensions`, `AdvertisesEncode`, `Decode(ReadOnlySpan<byte>, IRasterSink, CancellationToken)`. Its own comment
  defers probing and encoding to "when a consumer needs them" (engine spec §9.4).
- `FileFormat` (`Formats/FormatTypes.cs:7-22`) has 13 members and no plug-in member.
- `CodecRegistry.ProbeAsync` (`Formats/CodecRegistry.cs:111-134`) reads 16 bytes and sniffs a fixed signature
  table (PNG, JPEG, GIF, BMP, TIFF, PSD, DFP) plus a managed WebP check; anything else throws
  `UnsupportedFormatException`. Plug-ins are looked up by `FileFormat` only after the sniff has named one
  (`PluginFor`, `:80-86`; `DocumentManager.Open.cs:222`); an unplugged WebP throws `CodecUnavailableException`
  (`:223-224`). **A plug-in for a format the sniff does not know is unreachable today.**
- `Validate` (`:64-76`) refuses a plug-in for a built-in format and two plug-ins for one `FileFormat`, so two
  plug-ins for unnamed formats could not coexist even if they were reachable.
- `ProbeResult` is `(FileFormat Format, CodecSource Source, bool NeedsDevelop)` (`:20`), built at four sites, all in
  `CodecRegistry.cs`. Catalogue rows are `CodecDescriptor`s built from each plug-in's `Format` (`Compose`,
  `:90-104`); darkfoto's two catalogue consumers read only `Extensions` and `CanDecode`
  (`Startup/FileAssociations.cs:87-105`, `Shell/DropController.cs:352-358`).
- `FileFormat` is switched on in `DocumentManager.Open.cs:501-506` (metadata extraction, reached only on the WIC
  path) and twice in the editor's `Dialogs/ExportAsViewModel.cs:285-310` (export targets only). It is persisted only
  as an export preset's target format; nothing enumerates its values (`Enum.GetValues`) in either repository.

### 1.2 Saving and exporting

- `DocumentManager.SaveAsync(Document, path, DfpSaveOptions? options = null, progress, ct)`
  (`src/Darkraise.Imaging/Formats/DocumentManager.Save.cs:14-20`) already takes options:
  `public sealed record DfpSaveOptions(int PreviewMaxEdge = 2048)` (`Formats/Dfp/DfpWriter.cs:12`). It enqueues one
  **synchronous** `EngineJob.FromAction` on the Background lane of the worker pool (`Save.cs:26-30`;
  `Scheduling/EngineJob.cs:26-34`); that job pins a revision (`:31`), writes the `.dfp` through a `WicFactory` it
  opens itself (`:41-43`) and moves the save point to the pinned revision. Editing continues while it runs.
- The editor's `IDocumentSavePort.SaveAsync(path, progress, ct)` (`src/Darkraise.Imaging.Editor/Ports/SavePorts.cs:
  50-58`) passes `options: null` (`Ports/DocumentSaveAdapters.cs:25`) and maps only `OperationCanceledException` to
  `SaveOutcome.Cancelled()` and `IOException`, `UnauthorizedAccessException` and `FileFormatException` to
  `SaveOutcome.Refused(reason)` (`:28-44`); every other exception propagates to the caller.
- `ExportService.Encode` (`Formats/Export/ExportService.cs:107-149`) runs composite (`FlattenComposite`), then an
  optional resize, then an sRGB conversion only when `ColorMode == ConvertToSRgb`, then a per-encoder depth
  conversion inside each encoder (`:191`, `:198`, `:216`). The only `ExportService` instance lives in the editor's
  `ExportServiceAdapter` (`Ports/ExportServiceAdapter.cs:23`). A host holds an `IDocumentSurface`, whose
  `IExportPort` has only `ExportAsync` and `EstimateSizeAsync` (`Ports/IExportPort.cs:16-23`); `Document.Revisions`
  is internal (`Documents/Document.cs:129`). **No host can read flattened pixels today.** `CommandId.Flatten` is the
  layer command "Flatten Image", unrelated.
- The `.dfp` manifest (`Formats/Dfp/DfpManifest.cs`) carries `[JsonExtensionData]` on its DTOs, so a reader keeps
  unknown fields while it holds the manifest. `ToManifest` (`DfpDocumentSerializer.cs:44-99`) rebuilds the manifest
  from the revision on every save and carries only unknown nodes (`Document.UnknownNodes`, `Document.cs:108`) and
  develop members across, so **a re-save drops an unknown manifest-level field.**

### 1.3 The session and its workspace

- `ImageEditorWorkspace`'s constructor throws when its session already has one (`ImageEditorWorkspace.cs:49-50`,
  editor spec §10.2). It registers 41 commands on `session.Commands`, a `CommandDispatcher` whose `Register` throws
  on a duplicate id.
- **Every workspace closure reads the session-wide `host.Documents.Active`** (31 sites in
  `ImageEditorWorkspace.cs`, e.g. `:119-120`, `:140`, `:303`, `:657-667`, `:852`, `:1158`), never the workspace's
  own `ActiveDocument`. The session builds `ImageCommandRegistrar` over `host.Documents` (`ImageEditorSession.cs:
  48-50`; `ImageCommandRegistrar.cs:21`) and registers `SwapColors` and `ResetColors` (`:65-80`);
  `ShowExportDialogAsync` exports the session-wide active document (`:133`). `DevelopSessionCoordinator` tracks every
  document in the registry and follows `Active` (`Develop/DevelopSessionCoordinator.cs:90-94`, `325-339`,
  `637-649`). **Two workspaces today would be two views of one active document.**
- `ToolManager` (`Tools/ToolManager.cs:9-15`, `64-103`, `107`, `181`) owns the tool controllers, `Active`, the
  last-used tool per group, `SelectionModeState`, and the option view-models inside each controller. The workspace
  loads every option view-model from settings when it is constructed and persists them at teardown
  (`ImageEditorWorkspace.cs:873-874`, `946-950`).
- `ImageEditorSession.Status` is one `EditorStatus` (`ImageEditorSession.cs:100`); the workspace's `Status` returns
  it (`ImageEditorWorkspace.cs:1656`). `session.ReportUnavailable` is one setter, assigned by the workspace
  (`ImageEditorSession.cs:114`; `ImageEditorWorkspace.cs:774`). An export preset store is built per dialog open
  (`ImageEditorSession.cs:149`), not held by the session.
- Each workspace runs a `PanelLayoutController` over the settings' panel keys and subscribes to
  `host.Settings.Changed` (`ImageEditorWorkspace.cs:415-428`, `1209`).
- `EditorSessionOptions.DevelopPresets` is `required` (`EditorHost.cs:52`). Develop is wired in more places than
  its panel: `DevelopCommandRegistrar` registers six ids (`ImageEditorWorkspace.cs:766-773`), the options bar's
  Layers | Develop switch (`:932`; `ToolOptionsBarView.cs:665-680`), Undo's consult of the coordinator (`:116-139`),
  the shortcut scope (`:1158`), `IsDeveloping` checks in Fill, Quick Mask and `ReasonUnavailable`, and
  `PanelLayoutController`'s develop pane id. The Develop pane is always added (`PanelRegionView.cs:71`).
- Register row 31 deferred to this step: more than one workspace per session, `ShowDevelop`, and a session
  `SaveAsync`.

### 1.4 Menus

The editor draws no menu. darkfoto's `src/Darkfoto.App/Shell/MenuBarBuilder.cs` (209 lines) builds File, Edit,
Image, Layer, Select, Filter, View, Window and Help from `CommandId`s, with `MenuItemModel` rows (text, command,
shortcut text, enabled, checked, children) and placeholder rows for features not yet built; `MenuBarRefresher`
(90 lines) refreshes enabled and checked state. Select ▸ Quick Mask is checked from `workspace.IsChecked`
(`MenuBarBuilder.cs:148-151`; `ShellWindowBuilder.cs:504`), and the two mask rows' labels are rewritten live by
`ShellWindowBuilder` (`:510-511`), not by the refresher. The Window menu's panel toggles are editor commands.
`MenuBarRefresher.cs:41-43` records that a per-open menu refresh would need a `Darkraise.Win32UI` change.

### 1.5 The modder

Read for Part B. The modder references `Darkraise` and `Darkraise.Win32UI` as projects, plus the WindowsForms
framework reference (`DarkraiseModder.csproj:16-18`), and publishes NativeAOT. Its E6 editor is about 2,000 lines of
production code (`Services/ImageEdit/`, `Controls/ImageEditCanvas.cs`, `Views/Studio/ImageToolStrip.cs`,
`ImageResizeDialog.cs`, `DocumentHost.ImageEditing.cs`) and 2,256 lines of suites. Editable image tabs are GI (when
it converts to Bgra32), TEX and PNG; DDS, AFT, archive entries and animation canvases are viewers.
`ImageSaveEncoder` and `ImageSourceEncoding` hold the save table and the lossy warnings; E6's save encodes, asks,
checks the disk, then writes (`DocumentHost.ImageEditing.cs:296-336`). Nine regression suites touch image tabs; four
of them (`SaveHotkeyTest`, `EditorFocusTest`, `PaletteKeyNavTest`, `EditorToolbarsTest`) borrow
`ImageEditTest.GiBytes`/`DdsBytes`. `OpenDoc.Image` is typed `ImageView?` and six call sites assume it.

## 2. Decisions taken

- **D-MA1 — Layers survive in a `.dfp` sidecar (owner's choice).** Save writes the flattened picture into the game
  file and the layered document into a `.dfp` sidecar. Reopening prefers the sidecar while it still matches the game
  file (D-MA6). Rejected: flattening with layers lost on reopen, and hiding layers in the modder.
- **D-MA2 — The sidecar sits beside the file (owner's choice):** `texture.tex` and `texture.tex.dfp`. The modder has
  no packaging exclusion list, so sidecars ship with a mod; that is accepted. Rejected: an app-data store keyed by
  path, and a hidden folder inside the mod.
- **D-MA3 — DDS stays a viewer (owner's choice),** as do AFT, archive entries and animation canvases. Rejected: a
  decode-only DDS plug-in with Save disabled, and a DDS encoder.
- **D-MA4 — The editor's commands reach the modder through its menu bar (owner's choice),** as Edit, Image, Layer,
  Select, Filter and View menus and a Panels group (D-MA11), shown while an editable image tab is active.
  Rejected: a menu button inside the tab, and toolbar-band groups.
- **D-MA5 — The host saves; the codec seam gains probing, not encoding (owner's choice, approach A).** The modder
  keeps E6's encoder table and warnings and writes the game file itself, from pixels the framework flattens. The
  plug-in seam gains signature probing and a plug-in format with a string id. Rejected: encoding on the plug-in seam
  with an editor-side "save to source format" (approach B), which has no second consumer and would rebuild E6's
  warning flow inside the editor; and no plug-ins at all (approach C), which leaves the editor's Open and Place
  unable to read game files.
- **D-MA6 — The sidecar records a fingerprint of the game file in its manifest.** A new optional manifest field,
  `sourceFingerprint`, holds an opaque string the host supplies; the modder uses the SHA-256 of the game file's
  bytes as written. An older reader ignores the field, and a re-save by that reader drops it (§1.2), which makes the
  sidecar read as stale: the safe direction. No `minReader` bump. Rejected: XMP, which would overwrite a PNG's real
  XMP; timestamps, which copies and git checkouts break.
- **D-MA7 — Import PNG adds a layer (owner's choice).** In the modder it becomes an undoable "add the PNG as a new
  layer named after the file". Rejected: replacing every layer with the PNG.
- **D-MA8 — Framework now, modder later (owner's ruling).** Part A is planned and executed here; Part B in the modder
  repository on another machine. Part A therefore has no consumer in this repository but its tests and darkfoto; the
  programme's consumer is Part B.
- **D-MA9 — Each workspace takes its own document registry and owns its commands (owner's choice for the
  registry).** `ImageEditorWorkspace(session, IEditorDocuments documents)`: darkfoto passes its `DocumentRegistry`
  (unchanged behaviour), the modder a one-document registry per tab. Every registrar, coordinator, tool context and
  shortcut scope of a workspace reads that registry. Commands, shortcuts, status and the unavailable-command report
  move from the session to the workspace, so two workspaces register the same ids without colliding and the host
  routes keys and menus to the active tab's workspace. The selected tool, the tool options, the last-used tool per
  group, the selection mode and the colours stay on the session, so they are app-wide (D-ED1). Rejected: one session
  registry that every workspace mirrors with a second notion of "my document" in each of its 31 closures; and one
  session dispatcher that forwards each command to "the active workspace", a decision D-ED4 gives the host.
- **D-MA10 — The save callback is synchronous, and the host asks its questions before saving (owner's choice).**
  The save runs as a synchronous job on an engine worker (§1.2), so the callback that writes the flattened copy is a
  plain function that must not wait on the UI thread. Any question (a lossy encoding, layers being flattened, a file
  changed on disk) is asked on the UI thread before `SaveAsync` starts. Rejected: a callback that posts to the UI
  thread and blocks the worker on the answer, which risks deadlock and holds the pinned revision while a dialog is
  open.
- **D-MA11 — The panel toggles join the editor's menus (owner's choice).** `EditorMenus` also returns the panel
  show and hide rows as a Panels group; darkfoto places it in its Window menu where those rows are today, the modder
  wherever it puts the editor's menus. Rejected: each host listing panel toggles itself.
- **D-MA12 — Develop presets are optional unless Develop is shown (owner's choice).**
  `EditorSessionOptions.DevelopPresets` becomes nullable; `ImageEditorSession.Create` throws when `ShowDevelop` is
  true and it is null. Rejected: keeping it required, which makes the modder build a preset store nothing reads.
- **D-MA13 — Recovery can be turned off.** `RecoveryOptions.Enabled` (default true). The modder offers no recovery
  prompt, so its snapshots would be pure cost (engine candidates carry no source path, `RecoveryManager.cs:
  219-222`), and with recovery off a test engine locks no session directory (the shape of register row 38). When
  false, the engine creates no recovery store, takes no snapshot and runs no autosave timer.

# Part A — the framework seams (phase 3a, this repository)

**Rule for every Part A task:** no change to `Darkraise` or `Darkraise.Win32UI`. Part A touches only
`Darkraise.Imaging`, `Darkraise.Imaging.Editor`, their testing libraries and tests, and darkfoto. That rule is what
lets §5.1 skip the modder (§1.5); a task that needs to break it stops and asks.

## 3. Design

### 3.1 Plug-in probing and identity (`Darkraise.Imaging`)

- `FileFormat` gains `Plugin`.
- `IImageCodecPlugin` gains two default interface members, so darkfoto's WebP plug-in compiles unchanged:
  - `string FormatId => Format.ToString().ToLowerInvariant();` — a plug-in whose `Format` is `Plugin` overrides it
    with its own id (`"gi"`, `"ktex"`).
  - `bool Probe(ReadOnlySpan<byte> header, string extension) => false;` — `header` is the registry's 16 leading
    bytes (fewer for a shorter file); `extension` is the path's extension, lower case, with the dot.
- Probe order in `ProbeAsync`: the built-in signature table and the managed WebP check first, exactly as today (so a
  WebP file with no plug-in still fails with `CodecUnavailableException`); then, when nothing matched, each plug-in
  whose `Format` is `Plugin`, in registration order, until one's `Probe` returns true; then today's
  `UnsupportedFormatException`. A plug-in whose `Format` names a format the sniff knows is never asked to probe.
- `ProbeResult` gains `string? PluginId`, set when a plug-in's probe matched. `CodecDescriptor` gains the same, so
  the catalogue lists two `Plugin` rows apart. The open path looks the decoder up by `PluginId` for `Plugin`
  results and by `Format` otherwise (`PluginFor` gains the id).
- `Validate` refuses: a plug-in for a built-in format (today); two plug-ins with one `Format` unless that format is
  `Plugin` (today, narrowed); two plug-ins with one `FormatId`; a `Plugin` plug-in whose `FormatId` is empty or
  equals a built-in format's name.
- The three `FileFormat` switches need no `Plugin` arm: metadata extraction runs only on the WIC path, which a
  plug-in decode never takes, and the export dialog switches over the fixed export targets. The plan proves each
  unreachable with a test rather than adding a dead arm.
- The editor has no Open or Place file dialog of its own: `EditorHost` offers only `PickExportPath`
  (`EditorHost.cs:27`), and nothing under `src/Darkraise.Imaging.Editor` reads the catalogue. Choosing a file to open
  is the host's, so a host lists its plug-in extensions in its own picker (Part B, §9.3); darkfoto's Open filter is a
  constant of its own (`DarkfotoApplication.cs:29-35`). Corrected while planning 3a-1.

### 3.2 Flattened pixels, and a save that writes a flattened copy

- **Reading flattened pixels.** `ExportService` gains
  `public FlattenedImage FlattenToRgba8(DocumentRevision revision, CancellationToken ct)`, returning
  `FlattenedImage(SizeI Size, byte[] Rgba)`: straight, 8 bits per channel, RGBA order, converted to sRGB when the
  revision's profile is not sRGB. It composes the private helpers `Encode` already uses (`FlattenComposite`,
  `ConvertToSRgb`, the 16-to-8 depth conversion) and a BGRA-to-RGBA swap. **`Encode` is not changed**, so every
  export stays byte-identical; a test pins that.
- **A host reaches it through the surface.** `IExportPort` gains `Task<FlattenedImage> FlattenToRgba8Async(
  CancellationToken ct = default)`; `ExportServiceAdapter` pins the current revision and runs the flatten off the UI
  thread. `FakeDocumentSurface`'s export port in `tests/Darkraise.Imaging.Editor.Testing/Fakes` implements it.
- **A save that writes a flattened copy.** The existing `DfpSaveOptions` record gains one member:

  ```csharp
  public sealed record DfpSaveOptions(int PreviewMaxEdge = 2048)
  {
      // Runs on the engine worker that runs the save, after the revision is pinned and before the .dfp is
      // written. Receives that revision as FlattenToRgba8 returns it; writes whatever the host keeps beside
      // the .dfp; returns the fingerprint stored in the manifest, or null for none. It must not wait on the
      // UI thread (D-MA10). Throw SaveRefusedException to refuse with a message.
      public Func<FlattenedImage, CancellationToken, string?>? WriteFlattened { get; init; }
  }
  ```

  The save job builds its `ExportService` from the `WicFactory` it already opens. Order: pin the revision; when
  `WriteFlattened` is set, flatten it and call the callback; write the `.dfp` of the same pinned revision with
  `sourceFingerprint` set to the callback's result; move the save point to that revision.
- **Failure.** If the callback throws or is cancelled, or the `.dfp` write fails, the save point does not move. A new
  public `SaveRefusedException(string reason)` in `Darkraise.Imaging` is the callback's way to refuse;
  `DocumentSavePort` maps it to `SaveOutcome.Refused(reason)` beside the three types it maps today, and an
  `IOException` from the host's own write maps the same way already. `OperationCanceledException` stays
  `SaveOutcome.Cancelled()`. Whatever the callback already wrote stays written (the host writes atomically, so its
  file is either the old one or the new one). When the callback succeeded and the `.dfp` write then failed, the new
  game file and the old `.dfp` disagree and the old `.dfp`'s fingerprint no longer matches, so a host that checks it
  (Part B) treats that `.dfp` as stale. An edit made while the save runs is in neither file and leaves the document
  dirty.
- **The editor's port.** `IDocumentSavePort` gains `SaveAsync(path, DfpSaveOptions options, progress, ct)`; the
  existing member is unchanged, still passes no options and writes no fingerprint.
- **The fingerprint on open.** It is file provenance, not document state: not on the revision, not undoable. The
  `.dfp` reader sets `Document.SourceFingerprint` (`string?`), held beside `Document.UnknownNodes` the same way; it
  reaches the host through `IDocumentSurface.SourceFingerprint` (implemented by the editor's `DocumentSurface`,
  `Ports/EngineAdapters.cs:73`, and by `FakeDocumentSurface`) and `EditorDocument.SourceFingerprint`. A document
  opened from anything but a `.dfp` with the field has null.
- **Opening a sidecar for a game file.** A host opens the `.dfp` through `IDocumentOpenPort` and builds
  `new EditorDocument(surface, title, path, source, post)` with `path` set to the game file (`Canvas/EditorDocument.
  cs:33-50`); the constructor already takes any path, and the plan confirms nothing in the editor assumes `FilePath`
  names the file the surface was read from.

### 3.3 Several workspaces per session (`Darkraise.Imaging.Editor`, register row 31)

- **Construction.** `ImageEditorWorkspace(ImageEditorSession session, IEditorDocuments documents)`; the one-argument
  constructor is removed. The one-workspace guard goes. The session keeps a list of its workspaces; disposing a
  workspace removes it. `EditorHost.Documents` is removed: the registry belongs to each workspace (D-MA9).
- **Per workspace:** its `IEditorDocuments`; a `CommandDispatcher` (`workspace.Commands`); the `ShortcutManager`;
  the `EditorStatus` (`workspace.Status`); `ReportUnavailable`; a `ToolManager` holding the tool controllers bound to
  its canvas and the rail's commands; `ImageCommandRegistrar`, `SwapColors` and `ResetColors`, which move from the
  session; a `DevelopSessionCoordinator` over its own registry; `ShowExportDialogAsync`, which moves from the
  session and exports the workspace's active document; and everything already per workspace (canvas, rulers, rail,
  options bar, panels, free transform, inpaint lanes, Quick Mask, `CanvasFocus.Register`/`ReturnFrom`). Every one of
  the 31 `host.Documents.Active` reads becomes a read of the workspace's registry.
- **Per session:** a new `ToolSelection` holding the selected `ToolId`, the last-used tool per group, the tool option
  view-models and `SelectionModeState`. The session loads it from settings once, when the session is created, and
  persists it when the session is disposed. Each workspace's `ToolManager` follows it: selecting a tool in one
  workspace selects it in all, each activates its own controller, and `OptionsFor` reads the session's view-models.
  A workspace no longer loads or persists tool options, so a workspace built late never overwrites live values.
  Today's persist happens at workspace teardown; the plan confirms that darkfoto's shutdown disposes the session
  before its settings reach disk, and otherwise keeps a persist at each workspace's teardown as well, so darkfoto
  never loses a tool option on exit.
  Also per session: the foreground and background colours, the clipboard, the develop preset store (when Develop is
  shown) and `OperationTracker`.
- **Removed from the session:** `Commands`, `Status`, `ReportUnavailable`, `Workspace`, `ShowExportDialogAsync`.
  A message a session-level service posts (today `ImageEditorSession.cs:53`) goes to every workspace's status; a
  host shows the active one's.
- **Settings with several workspaces.** Each workspace's `PanelLayoutController` reads and writes the same panel
  keys; the last workspace to write a pane width wins. That is accepted.
- **Call sites.** In the framework: `ImageEditorWorkspace.cs:54`, its doc comment at `:1670`, `README.md:63`, and
  five test sites in three files. In darkfoto: `ShellWindowBuilder.cs:69` and `:268` (`session.Commands`) and `:278`
  (`session.Status`), plus the `EditorHost` construction (`:244-266`) losing `Documents` and the workspace
  construction gaining `DocumentRegistry`. darkfoto otherwise behaves exactly as before.

### 3.4 Hiding Develop

`EditorSessionOptions.ShowDevelop`, default true; `DevelopPresets` becomes nullable (D-MA12). When `ShowDevelop` is
false a workspace builds no `DevelopSessionCoordinator`, registers none of the six develop ids, adds no Develop pane
and no Layers | Develop switch, skips Undo's coordinator consult, and treats `IsDeveloping` as false wherever Fill,
Quick Mask, `ReasonUnavailable` and the shortcut scope read it; `PanelLayoutController` has no develop pane id. The
plan lists each site from `ImageEditorWorkspace.cs:766-773`, `:932`, `:116-139`, `:1158` and the `IsDeveloping`
reads. The menu rows for those commands (Image ▸ Develop, Image ▸ Edit in Editor) are left out of `EditorMenus`'
tree when Develop is hidden (§3.5).

A camera raw file then cannot open. It reaches the editor by two routes: a host's own open through
`IDocumentOpenPort`, where `NeedsDevelopException` (`Formats/DocumentManager.Open.cs:201-202`) arrives as it does
today and the host reports it; and the editor's own Place and paste-files paths, which have no catch today and would
reach the dispatcher's error handler. With Develop hidden, those two paths catch `NeedsDevelopException` and report
"Camera raw files need Develop, which this application does not show" through `host.ReportError`.

### 3.5 The editor's menus move into the editor

- `EditorMenus.Build(ImageEditorWorkspace workspace, Func<CommandId, string?> shortcutText)` returns the Edit,
  Image, Layer, Select, Filter and View menus and the Panels group (D-MA11) as `ImmutableArray<EditorMenuItem>`.
  It reads enabled state from `workspace.Commands`, checked state from `workspace.IsChecked` and live labels from
  `workspace.CommandLabel`. `EditorMenuItem` is today's `MenuItemModel` (text, command, shortcut text, enabled,
  checked, separator, children), moved and renamed. `EditorMenus.Refresh` re-reads enabled state, checked state and
  labels, so the two Quick Mask label rewrites move out of darkfoto's `ShellWindowBuilder` into it.
- A row bound to a host command (for example Edit ▸ Preferences…) stays in the editor's tree, enabled when the host
  registered that command on the workspace's dispatcher and disabled otherwise, as an unregistered command is today.
  The plan lists every such row. Rows for commands a session option removes (§3.4) are left out of the tree.
- darkfoto's `MenuBarBuilder` keeps File, Window and Help, splices the editor's menus between File and Window, and
  places the Panels group inside Window where its rows are today. A test pins darkfoto's full menu tree (text,
  command, shortcut, checked, separator positions) as identical before and after, including the live Quick Mask
  labels.

## 4. Out of scope, deliberately

- **Part B** (the modder's adoption and E6's removal): another repository and another machine (D-MA8).
- **Encoding on the plug-in seam** (D-MA5): register row 45.
- **Any change to what the editor does in darkfoto.** Nothing opens, paints, saves, exports or responds to a key
  differently; the menu tree is identical.
- **Any change to `Darkraise` or `Darkraise.Win32UI`** (the Part A rule).
- **Register rows 9 and 10** (deferred in step 1) and the step 1 and 2 follow-up rows, which stay open as they are.

## 5. Verification

### 5.1 Equivalence

Each task leaves, and the phase checkpoint proves against the baseline taken before Task 1:
- the framework's `Darkraise.Tests`, the imaging suite (`tools/test-imaging.sh`) and the editor suite
  (`tools/test-imaging.sh --project editor`) green, with only the two known font-golden failures of the 2b checkpoint
  if they still reproduce on the baseline;
- darkfoto's `Darkfoto.App.Tests` (one namespace per process), `Darkfoto.Engine.Native.Tests`,
  `Darkfoto.Verification.Tests` and GuiVerify (57/57) green, with register row 41's environmental Desktop failure
  handled as before;
- every darkfoto gate (format, AOT, startup path, deps) passing; csharpier clean at 130;
- every export byte-identical (§3.2);
- darkfoto's menu tree identical (§3.5) and its tab-switch timing within the 2a allowance.

The modder is not run: under the Part A rule nothing it references changes (§1.5), and this machine does not develop
it (D-MA8). The checkpoint confirms the rule with `git diff --stat` over `src/Darkraise` and `src/Darkraise.Win32UI`
showing nothing.

### 5.2 New tests

- **Probe:** a `Plugin` plug-in's probe reached only after the built-in table misses; registration order decides
  between two that both match; a weak header refused on the wrong extension; a WebP file with no plug-in still
  throws `CodecUnavailableException`; the decoder chosen by `PluginId`; the metadata and export switches never see
  `Plugin`.
- **Validate:** duplicate `FormatId`, an empty id, an id named like a built-in format, two `Plugin` plug-ins with
  different ids accepted.
- **Flatten:** an 8-bit sRGB document, a 16-bit document and a non-sRGB profile each flatten to the expected RGBA8;
  `FlattenToRgba8Async` through the port; every export format's bytes unchanged.
- **Save with a flattened copy:** the callback runs on a worker and receives the pinned revision's pixels while an
  edit lands mid-save; the save point moves only after both writes; `SaveRefusedException`, `IOException` and
  cancellation from the callback, and a failing `.dfp` write, leave the save point and the dirty flag unchanged and
  map to `Refused`, `Refused` and `Cancelled`; the fingerprint round-trips through the manifest; a plain save writes
  none; a re-save drops it.
- **Workspaces:** two workspaces on one session, each over a one-document registry, with separate documents, undo,
  dispatchers, status and command availability; a tool selected in one is selected in the other; a tool option
  changed in one is kept when a third workspace is built afterwards; disposing one leaves the others working; the
  guard test no longer expects a throw.
- **ShowDevelop = false:** no coordinator, no develop commands, no Develop pane or switch, no preset store required;
  Place and paste of a raw file report the error instead of reaching the dispatcher.
- **Recovery off:** an engine with `Enabled = false` creates no recovery directory and takes no snapshot.
- **Menus:** `EditorMenus` builds the expected tree, checked rows and labels from a workspace; Develop rows absent
  when hidden; darkfoto's menu snapshot.

## 6. Risks

- **darkfoto regressions from moving commands, status and the registry onto the workspace.** 226 occurrences of
  `.Commands` in darkfoto, most through local variables; the compiler finds every removed member, and the menu
  snapshot, GuiVerify and the App suite cover behaviour.
- **The 31 registry reads.** Missing one leaves a workspace acting on another workspace's document; only a host with
  two workspaces would see it. The two-workspace tests act through every registrar's commands.
- **Tool selection shared across workspaces** is new behaviour only for hosts with two workspaces. A gesture in
  progress in one workspace when the tool changes elsewhere is ended by that workspace's controller, as a tool switch
  ends it today.
- **A weak plug-in signature** (GI's `gi\0\0`) matching an unrelated file is guarded by the extension argument; the
  registry asks plug-ins only after every known format missed.
- **Flatten memory:** the largest document the engine allows (200 million pixels, `DocumentLimits`) flattens to
  800 MB of RGBA8, beside the composite buffer export already allocates. Game textures are at most 16,384 px per
  side (1 GiB at the absolute limit, 64 MiB for a typical 4,096-pixel texture); no new limit is added.

## 7. Definition of done

Every §5.2 test passes; §5.1 holds against the baseline; the editor README documents `ShowDevelop`, several
workspaces with their registries, `EditorMenus`, `DfpSaveOptions.WriteFlattened`, `FlattenToRgba8Async`,
`SaveRefusedException`, `RecoveryOptions.Enabled` and plug-in probing; the framework CHANGELOG records them; register
rows 3 (Part A) and 31 are done, row 31's wording ("the tool manager moves to the session") is corrected in its note
to D-MA9's split, and the hand-off row 44 is open; one commit per logical change in each repository, local only.

## 8. Plan shape

Two plans, each its own branch and checkpoint: **3a-1, the engine** (§3.1, §3.2 and D-MA13: probe, identity,
`FlattenToRgba8`, `WriteFlattened`, `SaveRefusedException`, the fingerprint, `RecoveryOptions.Enabled`), in the
framework only, plus the editor's two port members, which are small and test the engine end to end; then **3a-2, the
editor** (§3.3 to §3.5: workspaces, `ShowDevelop`, menus), in the framework and darkfoto, in place, never a worktree
(darkfoto builds against the framework's working tree through `DarkraisePath`).

# Part B — the modder's adoption (phases 3b and 3c, the modder repository)

This part is the approved design the modder session plans from. Paths are under the modder's
`src/DarkraiseModder/`. It assumes Part A is merged to the framework's `master`.

## 9. Phase 3b — the modder adopts the editor

1. **Composition.** The project references `Darkraise.Imaging` and `Darkraise.Imaging.Editor`. At startup `App`
   calls `ImagingProcess.Configure("darkraise-modder")`, creates one `EngineRuntime` with the two plug-ins below and
   `Recovery = new() { Enabled = false }` (D-MA13), and one `ImageEditorSession` with `ShowDevelop = false` and no
   develop presets, disposed on shutdown. `EditorHost`: settings as an `editor` section of `AppSettings` through the
   existing `SettingsStore`; errors and warnings through `Dialogs.Error` and `Diag.Log`; the root window as dialog
   host.
2. **Plug-ins** (`Services/ImageEdit/Codecs/`). `GiCodecPlugin` (`FormatId "gi"`) probes `gi\0\0` with extension
   `.gi`; `KtexCodecPlugin` (`"ktex"`) probes `KTEX` with `.tex`. Both decode through the existing `Darkraise.Games`
   readers into the sink as BGRA8. PNG is built into the engine and needs no plug-in.
3. **Opening an editable tab.** `PrepareImage` still decodes on a worker for `ImageSourceEncoding`, the change stamp
   and the view-only fallback. If `<file>.dfp` exists and its `SourceFingerprint` equals the SHA-256 of the game
   file's bytes, the tab opens the sidecar; otherwise it opens the game file, and a stale sidecar is reported in the
   status line ("Layers in texture.tex.dfp are out of date: the file changed outside the modder") and left untouched
   until the next save replaces it. `FilePath` is the game file either way (§3.2). The document opens with the tab,
   in a one-document `IEditorDocuments` owned by the tab; the tab's content is an empty panel, and the workspace is
   constructed over that registry and its `CreateView()` added to the panel on the tab's first activation, so a tab
   never shown costs a document but no editor controls.
4. **Saving.** On the UI thread, before anything is written (D-MA10): end any live gesture; run E6's size refusals;
   encode the current pixels once to learn the warning (`ImageSaveEncoder`), and ask the lossy warning and, for a
   document with more than one layer, "The game file gets the flattened picture; layers are kept in texture.tex.dfp
   beside it." — each once per tab; check the file on disk against the tab's stamp. Then
   `SaveAsync("<file>.dfp", new DfpSaveOptions { WriteFlattened = … })`. The callback, on the engine worker, encodes
   the flattened RGBA with `ImageSaveEncoder.Encode`, re-applies the size refusal to the encoded bytes (throwing
   `SaveRefusedException` with E6's message), writes with `WriteAllBytesAtomic`, and returns the SHA-256 of the bytes
   written. The unsaved-changes prompt refuses a save whose warning has not been confirmed yet, as today.
5. **Dirty, status, keys and menus.** `EditorDocument.IsDirty` changes drive `OpenDoc.Refresh` and `SyncDirty`.
   `OpenDoc.Image` stops assuming an `ImageView`: editable tabs carry an `ImageEdit` record (workspace, registry,
   document) that `KindFor`, `RaiseImageStatus` (now from `workspace.Status`), `EditorToFocus` and the four save
   gates read. `HandleGlobalChord` offers a chord to the active tab's `workspace.TryHandleKey` after the modder's
   own chords; Ctrl+S stays the modder's. The menu bar splices in `EditorMenus.Build(activeWorkspace, …)` while an
   editable image tab is active, the Panels group included.
6. **The toolbar band** keeps Import PNG, Export PNG and the backdrop on editable tabs; the editor's rail, options
   bar and panels replace E6's strip and band groups. Import PNG adds a layer (D-MA7). Export PNG writes
   `Surface.Export.FlattenToRgba8Async()` through `Png.Encode`.
7. **The Explorer tree** hides a `*.dfp` whose base file exists beside it and marks the base file as layered.

## 10. Phase 3c — the modder removes E6

Delete `ImageEditCanvas`, `ImageToolStrip`, `ImageResizeDialog`, `ImageEditSession`, `ImageUndoStack`, `PaintOps`,
`TransformOps`, `PixelImage`, `ImageToolState`, E6's editing suite sections and the `ActiveImageEditForTest` and
`OpenResizeDialogForTest` seams. Keep `ImageSaveEncoder`, `ImageSourceEncoding` and `ImageEditCorpusTest`. Before
deleting, move `GiBytes` and `DdsBytes` into a shared test-support file for the four suites that borrow them. A final
`rg` for every deleted type name finds nothing.

## 11. Verification for Part B

- **Equivalence in 3b, while E6 still exists:** for each row of E6's encoding table (GI 0/Bgra32, 0/Rgb565, 1, 2,
  3-4 fallback; TEX DXT1, DXT5, RGBA; PNG), a single-layer edit saved through the new path writes the same bytes as
  E6 saving the same pixels.
- **`MODDER_IMAGEEDITORTEST`** replaces E6's suite: open, paint, dirty, undo to clean; the save round-trips above
  with each warning asked once per tab and before any write; a layered save writing the sidecar, reopening from it,
  and a stale sidecar falling back with its message; a write failure leaving both files untouched and the tab dirty;
  Import PNG as a layer; keys reaching only the active tab and Left/Right not switching tabs; menus present only on
  image tabs; two image tabs with separate documents and undo and a shared tool.
- The suites that use E6's seams move onto the new ones; the regression keeps exactly its five baseline failures
  (programme register row 8).
- **Captures** (`MODDER_VERIFY_*`, dark and light): the editor in a GI tab, a layered tab, the menu bar on an image
  tab; each picture read before any visual claim.
- **NativeAOT:** the publish stays warning-free; the binary-size growth is recorded.
- **Owner, live:** a layered edit on a real texture, saved, reopened, and seen in the game.

## 12. Part B's risks and register rows

Risks: memory with many image tabs open (workspaces are built lazily; each engine document holds at least one
256 KiB tile); sidecars shipping inside mods (accepted, D-MA2); a file changed on disk between the UI-thread check
and the worker's write (the window is the save's duration; E6 has the same window between its check and its write).
Rows the modder session opens in its own register: packaging exclusions for sidecars, DDS/AFT/archive editing
(existing rows #110, #111, #113), and KTEX mip chains.

## 13. What the review corrected, and why it is recorded

The Fable review read the three repositories at the commits above. Recorded so a plan writer does not reintroduce
what it removed.

- **Majors.** `DfpSaveOptions` already existed and the engine save already took it, so §3.2 extends that record
  instead of defining a colliding one. Routing `Encode` through a new flatten would have converted colour before
  resizing and dropped 16-bit exports, so `FlattenToRgba8` reuses the helpers and `Encode` is untouched. The save is a
  synchronous worker job, so the callback is synchronous, refusals have a defined exception, and the modder asks its
  questions first (D-MA10). Every workspace closure read the session-wide active document, so each workspace now
  takes its own registry (D-MA9) and the session-level registrar, colour commands and export dialog move to it.
  Tool options loaded per workspace would have clobbered shared values on a late-built tab, so a session-level
  `ToolSelection` owns them. A host could not reach flattened pixels, so `IExportPort` gains
  `FlattenToRgba8Async`.
- **Minors.** D-MA6's "an older reader keeps the field" became "drops it on re-save". `DevelopPresets` became
  optional and the develop sites were listed in full (D-MA12, §3.4). The raw-file error routes were named.
  `EditorMenus` takes the workspace for checked state and labels, and the panel toggles joined it (D-MA11). The call
  site counts were corrected and `ReportUnavailable` moved to the workspace; export preset stores are per dialog, not
  per session. The save job builds its own `ExportService`, and the method avoids the name `Flatten`, which the layer
  command already uses. The fake surface was listed. The modder skip became a stated rule with a checkpoint check.
  Recovery became switchable (D-MA13). The modder's suite and reference counts were corrected. Concurrent pane-width
  writes were accepted in the text.
- **Nits.** `CanvasFocus.Return` is `Register`/`ReturnFrom`; "workspace" is defined once; `DocumentManager.Save.cs`
  is under `Formats/`.
- **Confirmed.** §3.1's citations, the WebP path, the reachability of the `FileFormat` switches, the absence of any
  enumeration of `FileFormat`, AOT and analyzer safety of default interface members, and the counts of 41
  registrations and 226 `.Commands` occurrences.
