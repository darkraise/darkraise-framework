# Imaging step 3 — a second host: the framework's seams, and the modder's adoption

**Written 2026-10-07**, from a read of darkraise-framework at `d1caf5db` (`master`), darkfoto at `db72bad4` (`main`)
and darkraise-modder at `59695eac` (`master`). Designed in conversation with the owner, who approved every section
before this draft was written.

**Why.** Step 3 of the imaging programme (register `docs/superpowers/registers/2026-10-05-imaging-programme.md`,
row 3; engine spec §0): darkraise-modder replaces its single-layer E6 image editor with the embedded
`Darkraise.Imaging.Editor`, so a modder user gets layers, adjustments, text, selections and the rest of darkfoto's
editor on GI and TEX textures.

**How the work is split (owner's ruling, D-MA8).** This machine develops the framework and darkfoto only. **Part A**
is phase 3a: the framework seams a second host needs, with darkfoto's small follow-on changes. It is planned and
executed in this repository. **Part B** is phases 3b and 3c: the modder's adoption and E6's removal. It is a hand-off,
planned and executed later in a session of the modder repository, against a framework that already has Part A. Part
B's design is approved; its details belong to that session's plan.

## 1. What is there

### 1.1 The codec seam

- `IImageCodecPlugin` (`src/Darkraise.Imaging/Formats/IImageCodecPlugin.cs:11-24`) is decode-only: `Format`,
  `Extensions`, `AdvertisesEncode`, `Decode(ReadOnlySpan<byte>, IRasterSink, CancellationToken)`. Its own comment
  defers probing and encoding to "when a consumer needs them" (engine spec §9.4).
- `FileFormat` (`Formats/FormatTypes.cs:7-22`) has 13 members and no plug-in member.
- `CodecRegistry.ProbeAsync` (`Formats/CodecRegistry.cs:111-134`) reads 16 bytes and sniffs a fixed signature
  table (PNG, JPEG, GIF, BMP, TIFF, PSD, DFP) plus a managed WebP check; anything else throws
  `UnsupportedFormatException`. Plug-ins are looked up by `FileFormat` only after the sniff has named one
  (`PluginFor`, `:80-86`; `DocumentManager.Open.cs:222`). **A plug-in for a format the sniff does not know is
  unreachable today.**
- `Validate` (`:64-76`) refuses a plug-in for a built-in format and two plug-ins for one `FileFormat`, so two
  plug-ins for unnamed formats could not coexist even if they were reachable.
- `ProbeResult` is `(FileFormat Format, CodecSource Source, bool NeedsDevelop)` (`:20`). Catalogue rows are
  `CodecDescriptor`s built from each plug-in's `Format` (`Compose`, `:90-104`).
- `FileFormat` is switched on in `DocumentManager.Open.cs:501-506` (metadata extraction) and twice in the editor's
  `Dialogs/ExportAsViewModel.cs:285-310`; it is persisted only as an export preset's target format
  (`ExportSettings.Format`), never as a source format.

### 1.2 Saving

- `IDocumentSavePort.SaveAsync(path, progress, ct)` (`src/Darkraise.Imaging.Editor/Ports/SavePorts.cs:50-58`)
  writes a `.dfp` of a pinned revision and moves the save point to it (`DocumentManager.Save.cs:14-81`). It never
  looks at the extension.
- `ExportService` (`Formats/Export/ExportService.cs:107-149`) flattens (`FlattenComposite`), optionally resizes,
  optionally converts to sRGB, and encodes PNG, JPEG or TIFF through WIC. An export never moves the save point.
  There is no public call that returns flattened pixels.
- The `.dfp` manifest (`Formats/Dfp/DfpManifest.cs`) carries `[JsonExtensionData]` on every extensible DTO; its
  stated policy is "unknown fields ignored-but-preserved, never a minReader bump".

### 1.3 The session and its workspace

- `ImageEditorWorkspace`'s constructor throws when its session already has one (`ImageEditorWorkspace.cs:49-50`,
  editor spec §10.2). It builds the `ToolManager` (`:651`) and the `ShortcutManager` (`:1144`) and registers 41
  commands on `session.Commands`, a `CommandDispatcher` whose `Register` throws on a duplicate id. Other registrars
  do the same.
- `ImageEditorSession.Status` is one `EditorStatus` (`ImageEditorSession.cs:100`), and the workspace's `Status`
  returns it (`ImageEditorWorkspace.cs:1656`).
- Register row 31 deferred to this step: more than one workspace per session, `EditorSessionOptions.ShowDevelop`,
  and a session `SaveAsync`. The Develop pane is always added (`PanelRegionView.cs:71`).

### 1.4 Menus

The editor draws no menu. darkfoto's `src/Darkfoto.App/Shell/MenuBarBuilder.cs` (209 lines) builds File, Edit,
Image, Layer, Select, Filter, View, Window and Help from `CommandId`s, with `MenuItemModel` rows (text, command,
shortcut text, enabled, checked, children) and placeholder rows for features not yet built; `MenuBarRefresher`
(90 lines) refreshes enabled and checked state. All but File, Window and Help are the editor's commands.

### 1.5 The modder

Read for Part B. The modder references `Darkraise` and `Darkraise.Win32UI` only (`DarkraiseModder.csproj:16-19`)
and publishes NativeAOT. Its E6 editor is about 2,000 lines of production code (`Services/ImageEdit/`,
`Controls/ImageEditCanvas.cs`, `Views/Studio/ImageToolStrip.cs`, `ImageResizeDialog.cs`,
`DocumentHost.ImageEditing.cs`) and 2,256 lines of suites. Editable image tabs are GI (when it converts to Bgra32),
TEX and PNG; DDS, AFT, archive entries and animation canvases are viewers. `ImageSaveEncoder` and
`ImageSourceEncoding` hold the save table and the lossy warnings. Nine regression suites touch image tabs; three of
them borrow `ImageEditTest.GiBytes`/`DdsBytes`. `OpenDoc.Image` is typed `ImageView?` and six call sites assume it.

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
  Select, Filter and View menus shown while an editable image tab is active. Rejected: a menu button inside the tab,
  and toolbar-band groups.
- **D-MA5 — The host saves; the codec seam gains probing, not encoding (owner's choice, approach A).** The modder
  keeps E6's encoder table and warnings and writes the game file itself, from pixels the framework flattens. The
  plug-in seam gains signature probing and a plug-in format with a string id. Rejected: encoding on the plug-in seam
  with an editor-side "save to source format" (approach B), which has no second consumer and would rebuild E6's
  warning flow inside the editor; and no plug-ins at all (approach C), which leaves the editor's Open and Place
  unable to read game files.
- **D-MA6 — The sidecar records a fingerprint of the game file in its manifest.** A new optional manifest field,
  `sourceFingerprint`, holds an opaque string the host supplies; the modder uses the SHA-256 of the game file's
  bytes as written. An older reader ignores and keeps the field under the manifest's versioning policy (§1.2), so
  no `minReader` bump. Rejected: XMP, which would overwrite a PNG's real XMP; timestamps, which copies and git
  checkouts break.
- **D-MA7 — Import PNG adds a layer (owner's choice).** In the modder it becomes an undoable "add the PNG as a new
  layer named after the file". Rejected: replacing every layer with the PNG.
- **D-MA8 — Framework now, modder later (owner's ruling).** Part A is planned and executed here; Part B in the modder
  repository on another machine. Part A therefore has no consumer in this repository but its tests and darkfoto; the
  programme's consumer is Part B.
- **D-MA9 — Each workspace owns its commands; the session owns the tool selection.** Commands, shortcuts and status
  move from the session to the workspace, so two workspaces register the same ids without colliding and the host
  routes keys and menus to the active tab's workspace. The selected tool, the tool options, the last-used tool per
  group and the colours stay on the session, so they are app-wide (D-ED1). Rejected: one session dispatcher that
  forwards each command to "the active workspace", which needs the session to decide which workspace is active, a
  decision D-ED4 gives the host.

# Part A — the framework seams (phase 3a, this repository)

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
  collides with a built-in format's name.
- Every `switch` on `FileFormat` gets an explicit `Plugin` arm or the plan shows the arm unreachable: metadata
  extraction returns no metadata for a plug-in decode (as a WebP plug-in decode does today), and the export dialog
  never sees `Plugin` because export targets are the fixed `ExportFormats.All`.

### 3.2 Flattened pixels, and a save that writes a flattened copy

- `ExportService` gains `public FlattenedImage Flatten(DocumentRevision revision, CancellationToken ct)`, returning
  `FlattenedImage(SizeI Size, byte[] Rgba)`: straight, 8 bits per channel, RGBA order, converted to sRGB when the
  revision's profile is not sRGB. It is the first three steps of today's private `Encode` (composite, sRGB
  conversion, depth reduction), which `Encode` now calls, plus a BGRA-to-RGBA swap. Resize stays export-only.
- `DocumentManager.SaveAsync` gains an overload taking `DfpSaveOptions`:

  ```csharp
  public sealed record DfpSaveOptions
  {
      // Runs after the revision is pinned and before the .dfp is written. Receives that revision flattened
      // (ExportService.Flatten); writes whatever the host keeps beside the .dfp; returns the fingerprint stored
      // in the manifest, or null for none. A throw fails the save.
      public Func<FlattenedImage, CancellationToken, Task<string?>>? WriteFlattened { get; init; }
  }
  ```

  Order: pin the revision; when `WriteFlattened` is set, flatten it and await the callback; write the `.dfp` of the
  same pinned revision with `sourceFingerprint` set to the callback's result; move the save point to that
  revision. If the callback throws or is cancelled, or the `.dfp` write fails, the save point does not move and the
  outcome is a failure carrying the message; whatever the callback already wrote stays written (the host writes
  atomically, so its file is either the old one or the new one). When the callback succeeded and the `.dfp` write
  then failed, the new file and the old `.dfp` disagree, and the old `.dfp`'s fingerprint no longer matches, so a
  host that checks it (Part B) treats that `.dfp` as stale rather than trusting it. An edit made while the save
  runs is never in either file and leaves the document dirty.
- `IDocumentSavePort` gains the matching overload, `SaveAsync(path, DfpSaveOptions, progress, ct)`; the existing
  member is unchanged and writes no fingerprint.
- The fingerprint is file provenance, not document state: it is not on the revision and is not undoable. The
  `.dfp` reader exposes it on the opened `Document` as `string? SourceFingerprint`, and it reaches the host through
  `IDocumentSurface.SourceFingerprint` and `EditorDocument.SourceFingerprint`. A document opened from anything but
  a `.dfp` with the field has null. A plain save (no options) writes no field, so re-saving a sidecar from darkfoto
  or an older build drops it and the modder then treats that sidecar as stale, which is the safe direction.

### 3.3 Several workspaces per session (`Darkraise.Imaging.Editor`, register row 31)

- The constructor's one-workspace guard goes. `ImageEditorSession` keeps a list of its workspaces instead of one
  `Workspace` reference; disposing a workspace removes it.
- **Per workspace:** a `CommandDispatcher` (`workspace.Commands`), the `ShortcutManager`, the `EditorStatus`
  (`workspace.Status`), the tool controllers bound to its canvas, and everything already per workspace (canvas,
  rulers, rail, options bar, panels, free transform, inpaint lanes, develop sessions, `CanvasFocus.Return`).
- **Per session:** the selected tool, the last-used tool per group, the tool option view-models, the foreground
  and background colours, the clipboard, the develop and export preset stores, and `OperationTracker`. A workspace
  follows the session's selected tool: selecting a tool in one workspace selects it in all, and each workspace
  activates its own controller for it.
- `ImageEditorSession.Commands` and `ImageEditorSession.Status` are removed. A message a session-level service
  posts (today `ImageEditorSession.cs:53`) goes to every workspace's status; a host shows the active one's.
- A host registers its own commands (New, Open, Save, Close, …) on each workspace's dispatcher. darkfoto has one
  workspace, so its composition reads `workspace.Commands` where it read `session.Commands` (two sites) and
  otherwise behaves exactly as before. In the framework seven sites in four files change the same way.

### 3.4 Hiding Develop

`EditorSessionOptions.ShowDevelop`, default true. When false, a workspace builds no Develop panel, registers no
`EnterDevelop` or `CommitDevelop`, and the session builds no develop preset store; opening a camera raw file
reports the existing "needs develop" outcome as a failure the host shows. darkfoto passes nothing and is unchanged.

### 3.5 The editor's menus move into the editor

- `EditorMenus.Build(CommandDispatcher commands, Func<CommandId, string?> shortcutText)` returns the Edit, Image,
  Layer, Select, Filter and View menus as `ImmutableArray<EditorMenuItem>`; `EditorMenuItem` is today's
  `MenuItemModel` (text, command, shortcut text, enabled, checked, separator, children), moved and renamed.
  `EditorMenus.Refresh` is the editor half of today's `MenuBarRefresher`.
- A row bound to a host command (for example Edit ▸ Preferences…) stays in the editor's tree, enabled when the
  host registered that command on the dispatcher and disabled otherwise, as an unregistered command is today. The
  plan lists every such row.
- darkfoto's `MenuBarBuilder` keeps File, Window and Help and splices the editor's menus between them. A test
  pins darkfoto's full menu tree (text, command, shortcut, separator positions) as identical before and after.

## 4. Out of scope, deliberately

- **Part B** (the modder's adoption and E6's removal): another repository and another machine (D-MA8).
- **Encoding on the plug-in seam** (D-MA5): a register row, for when a host needs the editor to write a plug-in
  format itself.
- **Any change to what the editor does in darkfoto.** Nothing opens, paints, saves, exports or responds to a key
  differently; the menu tree is identical.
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
- darkfoto's menu tree identical (§3.5) and its tab-switch timing within the 2a allowance.

The modder is not run: Part A changes only `Darkraise.Imaging` and `Darkraise.Imaging.Editor`, which the modder does
not reference (§1.5), and this machine does not develop it (D-MA8).

### 5.2 New tests

- **Probe:** a `Plugin` plug-in's probe reached only after the built-in table misses; registration order decides
  between two that both match; a weak header refused on the wrong extension; a WebP file with no plug-in still
  throws `CodecUnavailableException`; the decoder chosen by `PluginId`.
- **Validate:** duplicate `FormatId`, an empty id, an id named like a built-in format, two `Plugin` plug-ins with
  different ids accepted.
- **Flatten:** an 8-bit sRGB document, a 16-bit document and a non-sRGB profile each flatten to the expected RGBA8;
  `Encode`'s exports are byte-identical before and after the extraction.
- **Save with a flattened copy:** the callback receives the pinned revision's pixels while an edit lands mid-save;
  the save point moves only after both writes; a throwing or cancelled callback, and a failing `.dfp` write, leave
  the save point and the dirty flag unchanged; the fingerprint round-trips through the manifest; a manifest with the
  field opens in a reader that does not model it, and a plain save drops it.
- **Workspaces:** two workspaces on one session, each with its own document, undo, dispatcher and status; a tool
  selected in one is selected in the other; disposing one leaves the other working; the guard test no longer
  expects a throw.
- **ShowDevelop = false:** no Develop panel, no develop commands registered, no preset store; a raw open reports the
  failure.
- **Menus:** `EditorMenus` builds the expected tree from a dispatcher; darkfoto's menu snapshot.

## 6. Risks

- **darkfoto regressions from moving commands and status onto the workspace.** 226 lines in darkfoto mention
  `.Commands`, most through local variables; the compiler finds every `session.Commands`, and the menu snapshot,
  GuiVerify and the App suite cover behaviour.
- **Tool selection shared across workspaces** is new behaviour only for hosts with two workspaces; darkfoto has one.
  A gesture in progress in one workspace when the tool changes elsewhere is ended by that workspace's controller, as
  a tool switch ends it today.
- **A weak plug-in signature** (GI's `gi\0\0`) matching an unrelated file is guarded by the extension argument; the
  registry asks plug-ins only after every known format missed.
- **Flatten memory:** the largest document the engine allows (200 million pixels, `DocumentLimits`) flattens to
  800 MB of RGBA8, beside the composite buffer export already allocates. Game textures are at most 16,384 px per
  side (1 GiB at the absolute limit, 64 MiB for a typical 4,096-pixel texture); no new limit is added.

## 7. Definition of done

Every §5.2 test passes; §5.1 holds against the baseline; the editor README documents `ShowDevelop`, several
workspaces, `EditorMenus`, `DfpSaveOptions`, `Flatten` and plug-in probing; the framework CHANGELOG records them;
register rows 3 (Part A) and 31 are done and the hand-off row for Part B is open; one commit per logical change in
each repository, local only.

## 8. Plan shape

Two plans, each its own branch and checkpoint: **3a-1, the engine** (§3.1, §3.2: probe, identity, `Flatten`,
`DfpSaveOptions`, the fingerprint) in the framework only; then **3a-2, the editor** (§3.3 to §3.5: workspaces,
`ShowDevelop`, menus) in the framework and darkfoto, in place, never a worktree (darkfoto builds against the
framework's working tree through `DarkraisePath`).

# Part B — the modder's adoption (phases 3b and 3c, the modder repository)

This part is the approved design the modder session plans from. Paths are under the modder's
`src/DarkraiseModder/`. It assumes Part A is merged to the framework's `master`.

## 9. Phase 3b — the modder adopts the editor

1. **Composition.** The project references `Darkraise.Imaging` and `Darkraise.Imaging.Editor`. At startup `App`
   calls `ImagingProcess.Configure("darkraise-modder")`, creates one `EngineRuntime` with the two plug-ins below,
   and one `ImageEditorSession` with `ShowDevelop = false`, disposed on shutdown. `EditorHost`: settings as an
   `editor` section of `AppSettings` through the existing `SettingsStore`; errors and warnings through
   `Dialogs.Error` and `Diag.Log`; the root window as dialog host; the editable image tabs as `IEditorDocuments`.
   Crash recovery runs with the engine's defaults; the modder shows no recovery prompt (register row).
2. **Plug-ins** (`Services/ImageEdit/Codecs/`). `GiCodecPlugin` (`FormatId "gi"`) probes `gi\0\0` with extension
   `.gi`; `KtexCodecPlugin` (`"ktex"`) probes `KTEX` with `.tex`. Both decode through the existing `Darkraise.Games`
   readers into the sink as BGRA8. PNG is built into the engine and needs no plug-in.
3. **Opening an editable tab.** `PrepareImage` still decodes on a worker for `ImageSourceEncoding`, the change stamp
   and the view-only fallback. If `<file>.dfp` exists and its `SourceFingerprint` equals the SHA-256 of the game
   file's bytes, the tab opens the sidecar; otherwise it opens the game file, and a stale sidecar is reported in the
   status line ("Layers in texture.tex.dfp are out of date: the file changed outside the modder") and left untouched
   until the next save replaces it. `FilePath` is the game file either way. The document opens with the tab; the
   tab's content is an empty panel, and the workspace is constructed and its `CreateView()` added to that panel on
   the tab's first activation, so a tab never shown costs a document but no editor controls.
4. **Saving.** `SaveAsync("<file>.dfp", new DfpSaveOptions { WriteFlattened = … })`. The callback runs E6's steps
   unchanged — size refusals, the lossy warning once per tab, the changed-on-disk check, `ImageSaveEncoder.Encode`
   on the flattened RGBA, `WriteAllBytesAtomic` — and returns the SHA-256 of the bytes written. The first save of a
   document with more than one layer adds a warning: "The game file gets the flattened picture; layers are kept in
   texture.tex.dfp beside it." The unsaved-changes prompt refuses a save whose warning has not been confirmed, as
   today.
5. **Dirty, status, keys and menus.** `EditorDocument.IsDirty` changes drive `OpenDoc.Refresh` and `SyncDirty`.
   `OpenDoc.Image` stops assuming an `ImageView`: editable tabs carry an `ImageEdit` record (workspace and
   document) that `KindFor`, `RaiseImageStatus` (now from `workspace.Status`), `EditorToFocus` and the four save
   gates read. `HandleGlobalChord` offers a chord to the active tab's `workspace.TryHandleKey` after the modder's
   own chords; Ctrl+S stays the modder's. The menu bar splices in `EditorMenus` while an editable image tab is
   active.
6. **The toolbar band** keeps Import PNG, Export PNG and the backdrop on editable tabs; the editor's rail, options
   bar and panels replace E6's strip and band groups. Import PNG adds a layer (D-MA7). Export PNG writes
   `ExportService.Flatten` through `Png.Encode`.
7. **The Explorer tree** hides a `*.dfp` whose base file exists beside it and marks the base file as layered.

## 10. Phase 3c — the modder removes E6

Delete `ImageEditCanvas`, `ImageToolStrip`, `ImageResizeDialog`, `ImageEditSession`, `ImageUndoStack`, `PaintOps`,
`TransformOps`, `PixelImage`, `ImageToolState`, E6's editing suite sections and the `ActiveImageEditForTest` and
`OpenResizeDialogForTest` seams. Keep `ImageSaveEncoder`, `ImageSourceEncoding` and `ImageEditCorpusTest`. Before
deleting, move `GiBytes` and `DdsBytes` into a shared test-support file for the three suites that borrow them. A
final `rg` for every deleted type name finds nothing.

## 11. Verification for Part B

- **Equivalence in 3b, while E6 still exists:** for each row of E6's encoding table (GI 0/Bgra32, 0/Rgb565, 1, 2,
  3-4 fallback; TEX DXT1, DXT5, RGBA; PNG), a single-layer edit saved through the new path writes the same bytes as
  E6 saving the same pixels.
- **`MODDER_IMAGEEDITORTEST`** replaces E6's suite: open, paint, dirty, undo to clean; the save round-trips above
  with each warning asked once per tab; a layered save writing the sidecar, reopening from it, and a stale sidecar
  falling back with its message; a write failure leaving both files untouched and the tab dirty; Import PNG as a
  layer; keys reaching only the active tab and Left/Right not switching tabs; menus present only on image tabs; two
  image tabs with separate undo and a shared tool.
- The suites that use E6's seams move onto the new ones; the regression keeps exactly its five baseline failures
  (programme register row 8).
- **Captures** (`MODDER_VERIFY_*`, dark and light): the editor in a GI tab, a layered tab, the menu bar on an image
  tab; each picture read before any visual claim.
- **NativeAOT:** the publish stays warning-free; the binary-size growth is recorded.
- **Owner, live:** a layered edit on a real texture, saved, reopened, and seen in the game.

## 12. Part B's risks and register rows

Risks: memory with many image tabs open (workspaces are built lazily; each engine document holds at least one
256 KiB tile); sidecars shipping inside mods (accepted, D-MA2). Rows the modder session opens in its own register: a
recovery prompt, packaging exclusions for sidecars, DDS/AFT/archive editing (existing rows #110, #111, #113), and
KTEX mip chains.
