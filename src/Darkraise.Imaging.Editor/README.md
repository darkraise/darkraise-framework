# Darkraise.Imaging.Editor

An embeddable image editor over `Darkraise.Imaging`. A host creates an `ImageEditorSession`, shows an
`ImageEditorWorkspace` and asks for the features it wants: the canvas with the Move, Crop, Hand and Zoom tools is
always there, and every other tool, panel and capability is one `EditorFeatures` flag, off unless the host turns it
on. The package references only .NET, `Darkraise` and `Darkraise.Win32UI`, and grants internals only to
`Darkraise.Imaging.Editor.Testing` and its own tests. A host's tests reach the editor's internal seams through the
testing library's drivers.

## A minimal host

```csharp
ImagingProcess.Configure("myapp"); // recovery root, scratch files and test hooks follow this name
var engine = EngineRuntime.Create(new EngineOptions().UseWindowsImaging());
var session = ImageEditorSession.Create(
    engine,
    EditorHost.ForWindow(window, new InMemoryEditorSettingsStore()),
    new EditorSessionOptions
    {
        Clipboard = ClipboardService.Create(engine, () => window.Handle),
        Features = EditorFeatures.LayersPanel | EditorFeatures.Brush | EditorFeatures.Eraser | EditorFeatures.ColorPanel,
    }
);
var documents = new DocumentRegistry(); // this workspace's documents and the active one
var workspace = new ImageEditorWorkspace(session, documents);
window.Add(workspace.CreateView());
documents.ActiveChanged += (_, _) => workspace.ActiveDocument = documents.Active;
window.PreviewKeyDown += workspace.TryHandleKey; // the editor never hooks a window itself
```

The host owns the window, the document list and the document lifecycle (New, Open, Save, Close); the editor owns
the canvas, tools, panels and their commands. A session holds any number of workspaces; each takes its own
document list.

- **`EditorHost.ForWindow(window, settings)`** fills all nine members of `EditorHost` from a Win32UI window: errors
  and warnings open themed dialogs, Export As asks through the framework's save dialog, and layout, focus, the
  modal test and the UI-thread marshaller are the window's own. Replace any member with a `with` expression. A
  host that builds the record by hand must set every member: all nine are required.
- **`InMemoryEditorSettingsStore`** keeps the editor's settings for the life of the process. A host with a
  settings file implements `IEditorSettingsStore` over it.
- **`ClipboardService.Create(engine, ownerWindow)`** is Cut, Copy and Paste over the Windows clipboard. The public
  constructor takes a host's own transport.
- **`Features`** is fixed for the session's lifetime. A host that wants another set disposes the session and
  creates one.
- **`EngineOptions`** also takes the host's own codecs and the recovery switch (both below).

darkfoto's `ShellWindowBuilder` is the full host: it asks for `EditorFeatures.All`, docks the workspace's parts
individually instead of `CreateView()`, builds its menu from `EditorMenus.Build(workspace, shortcutText)`, registers
its own commands on `workspace.Commands`, and mirrors `workspace.Status` in its status bar. The Win32UI Demo's
three `Image Editor` pages show the baseline, a subset and everything, with a checkbox per flag.

## The baseline

A session whose `Features` is `EditorFeatures.None` has exactly this, and no flag removes any of it:

- **Canvas:** the canvas, pan and zoom by gesture, Space for the temporary pan.
- **Tools:** Move, Crop, Hand and Zoom, with their options strips and their rail chords (V, C, H, Z).
- **History:** Undo, Redo, Step Backward and the alternate Redo chord.
- **Clipboard:** Cut, Copy, Copy Merged and Paste, files included.
- **Image:** Image Size…, Canvas Size…, Reveal All, the four canvas rotations and the two canvas flips.
- **View:** Zoom In, Zoom Out, Fit on Screen, Actual Pixels.
- **Export:** `ImageEditorWorkspace.ShowExportDialogAsync`, which a host reaches from its own File menu.
- **Host commands:** every `CommandId` a host registers itself (File, Help and diagnostics ids) stays bindable.
- **Chrome:** the zoom capsule over the canvas, the command search (`CommandSearch`, Ctrl+F), the screen modes
  (`CycleScreenMode`, F; Tab on the canvas hides the panels, `TogglePanels`) and the four built-in layouts
  (`ApplyLayout1` to `ApplyLayout4`, Alt+1 to Alt+4).

## Features

`EditorSessionOptions.Features` is an `EditorFeatures` value: one flag per tool, panel and capability, and a flag
is on when `features.HasFlag(flag)`. What a disabled flag owns is not built: no tool controller, no command, no
panel, no menu row and no shortcut, so its key reaches the focused control and the host may bind it.

| Flag | Tools | Commands | Panel and other chrome |
|---|---|---|---|
| `LayersPanel` | | `NewLayer`, `DuplicateLayer`, `DeleteLayer`, `TogglePanelLayers`, `TogglePanelHistogram` | Layers panel; the Histogram, Navigator and Info panel; the Layer menu |
| `LayerMasks` | | the seven `*LayerMask*` ids | Layer ▸ Layer Mask |
| `LayerGroups` | | `GroupLayers`, `UngroupLayers` | |
| `LayerMerging` | | `MergeDown`, `MergeVisible`, `Flatten`, `Rasterize` | |
| `LayerClipping` | | `ClipToBelow` | |
| `LayerTransform` | | the three `RotateLayer*` and two `FlipLayer*` ids | Layer ▸ Transform |
| `Brush`, `Pencil`, `Eraser` | the tool of that name | | |
| `PaintBucket`, `Gradient` | the tool of that name | | Gradient brings the gradient editor dialog |
| `Eyedropper` | Eyedropper | | |
| `Fill` | | `Fill` | the Fill dialog |
| `ColorPanel` | | `TogglePanelColor` | Color panel |
| `Marquee` | rectangular and elliptical marquee | | |
| `Lasso` | lasso and polygonal lasso | | |
| `MagicWand` | magic wand | | |
| `QuickMask` | | `ToolQuickMask` | the rail's Quick Mask button |
| `CloneStamp` | clone stamp | | |
| `SpotHealing` | spot healing brush | | |
| `HealingBrush` | healing brush | | |
| `ContentAwareFill` | | `ContentAwareFill` | the Fill dialog's content-aware choice; the context bar's Content-Aware Fill |
| `Text` | type | | the font catalogue |
| `Shapes` | shapes | | |
| `FreeTransform` | | `FreeTransform` | |
| `DistortPerspective` | | `Distort`, `Perspective` | |
| `HistoryPanel` | | `TogglePanelHistory` | History panel |
| `Rulers` | | `ToggleRulers` | both rulers |
| `Guides` | | `ToggleGuides` | the guide overlay, guide drags, snapping to guides |
| `Grid` | | `ToggleGrid` | the grid, snapping to the grid |
| `AdjustmentLayers` | | the nine `NewAdjustment*` ids, `TogglePanelProperties`, `TogglePanelAdjustments` | Adjustments and Properties panels; the adjustment presets |
| `Develop` | | the six Develop ids, `ToggleClippingOverlay` | Develop panel, the Edit and Develop view switch, the clipping display, the compare views, preset thumbnails, section switches |
| `Preferences` | | (the host registers `Preferences`) | Edit ▸ Preferences… and its chord |
| `Slices` | Slice | `ToggleSlices`, `ToolSlice`, `TogglePanelSlices` | the slice outlines on the canvas; the Slices panel |

A flag that needs another carries its bit, so asking for it turns the other on and no combination is invalid:

| Flag | Carries | Because |
|---|---|---|
| `LayerMasks`, `LayerGroups`, `LayerMerging`, `LayerClipping`, `LayerTransform`, `AdjustmentLayers` | `LayersPanel` | Each acts on rows a person selects in the Layers panel. |
| `QuickMask` | `Brush` | Quick Mask is painted. |
| `ContentAwareFill` | `Fill` | It is an option of the Fill dialog. |
| `Guides` | `Rulers` | A guide is pulled out of a ruler. |

Removing a flag another one carries turns that one off too: `EditorFeatures.All & ~EditorFeatures.LayersPanel`
leaves the six flags that carry it off.

Some pieces belong to several flags and have none of their own. "Any selection flag" means any of `Marquee`,
`Lasso`, `MagicWand` and `QuickMask`:

| Piece | Present with |
|---|---|
| `SelectAll`, `Deselect`, `ReselectLast`, `InvertSelection`, `ToggleExtras`, Image ▸ Crop, the Select menu | any selection flag |
| Layer Mask ▸ From Selection | `LayerMasks` and any selection flag |
| `SwapColors`, `ResetColors` | any flag of `Painting` |
| `BrushSmaller`, `BrushLarger` | any of `Brush`, `Pencil`, `Eraser`, `CloneStamp`, `HealingBrush`, `SpotHealing` |
| the panel column | any enabled panel |

The group names are unions: `Layers`, `Painting`, `Selections`, `Retouching`, `Transform`, `GuidesAndGrid` and
`All`.

- **Develop** needs `EditorSessionOptions.DevelopPresets`; `ImageEditorSession.Create` refuses the flag without
  it. Without the flag, a camera raw file pasted onto the canvas reports
  `ImageEditorWorkspace.DevelopHiddenRawMessage`, and a host's own Open still meets `NeedsDevelopException` for a
  raw file and reports it.
- **Layers without the Layers panel.** A document has layers whether or not the panel is shown. Without
  `LayersPanel` the target is the top layer on open and the newest layer after a paste, and the Move tool always
  picks the topmost layer under the press.
- **Chrome.** `Canvas`, `Rail`, `Options`, `Panels`, `RulerTop` and `RulerLeft` exist for every feature set, so
  docking code never branches on features; a part with nothing to show is invisible and takes no space.
  `workspace.QuickMask` throws without `EditorFeatures.QuickMask`.
- **Settings.** Nothing new is saved. A disabled ruler, guide or grid flag reads as off whatever the settings
  hold, and a saved shortcut for a disabled command stays in the settings untouched.
- **Slices.** The Slice tool (K, beside Crop on the rail) draws a slice on a drag over empty canvas, selects
  on a click (Shift adds, Ctrl toggles), moves the selection on a drag, resizes the one selected slice from
  its handles, and nudges the selection with the arrows (Shift: 10 pixels). Each draw, move, resize or nudge
  is one history entry; selecting is not. `workspace.SliceSelection` reads and replaces the selection, and
  `SliceSelectionChanged` follows it; it is cleared when the active document changes.

## Menus

`EditorMenus.Build(workspace, shortcutText)` returns the menus as `EditorMenuItem` trees: only the rows the
features enable, and only the menus and submenus that keep a row. `EditorMenus.Project` makes the `Menu` controls
and `EditorMenus.Refresh` re-reads enabled state, checks and the Layer Mask labels on every `AvailabilityChanged`.

| Menu | Rows (flag in brackets; none means baseline) |
|---|---|
| Edit | Undo, Redo · Cut, Copy, Copy Merged, Paste · Fill… [`Fill`] · Free Transform [`FreeTransform`], Distort, Perspective [`DistortPerspective`] · Preferences… [`Preferences`] |
| Image | Image Size…, Canvas Size…, Crop [any selection flag], Develop, Edit in Editor [`Develop`], Reveal All · the four rotations · the two flips |
| Layer [`LayersPanel`] | New Layer, New Adjustment Layer ▸ [`AdjustmentLayers`], Duplicate Layer, Delete Layer · Clip to Layer Below [`LayerClipping`] · Transform ▸ [`LayerTransform`] · Layer Mask ▸ [`LayerMasks`] · Group Layers, Ungroup Layers [`LayerGroups`], Merge Down, Merge Visible, Flatten Image · Rasterize Layer [`LayerMerging`] |
| Select [any selection flag] | All, Deselect, Reselect, Inverse · Edit in Quick Mask Mode [`QuickMask`] |
| View | Zoom In, Zoom Out, Fit on Screen, Actual Pixels · Extras [any selection flag], Rulers [`Rulers`], Guides [`Guides`], Grid [`Grid`], Slices [`Slices`] |
| Panels (`EditorMenus.PanelsMenuText`) | Histogram [`LayersPanel`], Slices [`Slices`], Layers [`LayersPanel`], History [`HistoryPanel`], Color [`ColorPanel`], Properties, Adjustments [`AdjustmentLayers`] |

A baseline session gets Edit, Image and View. Edit ▸ Preferences… is built with the `Preferences` flag and is
enabled once the host registers `CommandId.Preferences` on the workspace; without the flag that registration is
ignored. A host finds a menu by its text, not by its position: a menu with no row is not returned.

## Slices

With `EditorFeatures.Slices` the Slices panel sits in the column above Layers, open by default: a filter box, the
count ("1,024 regions", "3 of 1,024" while filtered), one row per slice and a toolbar. Up and Down move the
selection the panel shares with the canvas, Enter calls `workspace.ZoomToSlice(id)` (which fits the canvas on the
slice; an unknown id does nothing), F2 renames inline and Delete removes, each one history entry.

A host adds its own actions through `workspace.SlicesPanel.AddAction(new SliceAction(label, shortcut, inToolbar,
inRowMenu, isEnabled, invoke))`, before or after a document opens. The toolbar and the row menu list the host's
actions in the order added, then the built-in Rename and Remove. A host action with a built-in's label (ignoring
case) replaces it, and adding a label the host already used replaces that action in place. A host that wants Rename
in the middle of its toolbar adds its own "Rename" whose `invoke` calls `workspace.SlicesPanel.BeginRename()`. A
shortcut that is a bare key ("F2", "Delete") runs the enabled action while the list has focus; one with modifiers
is shown in the menu only and left to the host's own commands.

`workspace.SlicesPanel.CountHeaderText`, `RowTexts`, `EmptyStateText` and `FilterText` (read and write) read the
attached panel; with no panel (the flag off, or no document) they read `""`, an empty list, null and `""`.

A host that knows a document's slices before it opens passes them to `IDocumentOpenPort.OpenAsync(path, progress,
ct, slices)` or `IDocumentCreatePort.CreateFromSurfaceAsync(..., ct, slices)`: the document starts with them, with
no history entry and clean, and for a `.dfp` they replace the slices the file stored. Null keeps what the file holds.

## The canvas host and its floating chrome

`workspace.CanvasHost` is a panel holding the canvas and an overlay layer above it. The overlay carries the floating
chrome: the zoom capsule (bottom right), the context bar under a selection, the long-operation line and capsule, and
the command search. `CreateView()` docks `CanvasHost`; a host that docks the parts itself docks `CanvasHost` where it
docked `Canvas`. `workspace.Canvas` is still the same `CanvasControl`, so a host that keeps docking it builds and runs
as before, without the floating chrome; the command search then reports itself unavailable, since its card has no
overlay on screen to sit in.

- **Context bar.** After a selection it offers Fill, Content-Aware Fill, Mask, Invert, Deselect and the remaining
  Select commands, each an existing command id, built only when its feature is on and greyed when the command
  cannot run. It hides during a drag, in canvas-only mode, in Develop and in Quick Mask.
  `EditorSettings.ShowContextBar` (default true) turns it off.
- **Long operations.** `EditorSessionOptions.DrawOperationProgress` (default true) draws `session.Operations` in the
  overlay and the editor's status line; a host that draws its own progress sets it false.
- **Readouts.** Marquee, crop, shape, move and Free Transform drags show their size, position or angle on a plate
  beside the pointer (`IToolController.Readout`). Alt with the right button on a painting tool sets size and
  hardness on the canvas; the right button alone opens the brush picker.
- **Status hints.** `EditorStatus.Hint` says what the next drag does with the keys held now, and
  `EditorStatus.Modifiers` holds those keys; the editor's own status line shows both, and a host that mirrors
  `workspace.Status` reads them as data.

## Command search

Ctrl+F (`CommandId.CommandSearch`, Global, rebindable) opens a card at the top centre of the canvas. It lists what
can run now: the editor's commands, titled as their menu rows are (or after their id, `CommandLabel.For`, without
one), every tool, and the adjustment presets ("Curves: …"). The host's own commands — File, Help and diagnostics ids,
which the editor never registers — are listed only when the host titles them:

```csharp
new EditorSessionOptions
{
    Clipboard = clipboard,
    Features = EditorFeatures.All,
    CommandTitles = id => id switch
    {
        CommandId.Save => "Save",
        CommandId.Open => "Open…",
        _ => null,
    },
};
```

Typing matches the start of any word, case ignored, with the matched letters bold. The last ten entries run come
first (`EditorSettings.RecentCommands`, newest first), then Adjustments, Tools and Commands. Up and Down move, Enter
runs, Escape closes; a host that routes its window keys to `workspace.TryHandleKey` gets those keys to the card
ahead of the field. `workspace.CommandSearch` opens, fills and closes it from code.

## Layouts and screen modes

- **Screen modes.** F (`CycleScreenMode`) cycles `workspace.ScreenMode` through `EditorScreenMode.Standard`,
  `PanelsAsIcons` (the panel column folded into `workspace.IconStrip`, each icon opening its panel as a flyout) and
  `CanvasOnly` (rail, strip and panels hidden). Tab, while the canvas has the keyboard, hides and restores the panels
  (`TogglePanels`); everywhere else Tab still moves focus, and Shift+Tab leaves the canvas
  (`Control.WantsShiftTabKey`). A host that docks the parts itself docks `workspace.IconStrip` beside
  `workspace.Panels`.
- **Layouts.** `EditorSettings.Layouts` holds named `SavedLayout`s (a `PanelLayoutSettings` and the icon-strip
  choice) and `EditorSettings.ActiveLayout` the one in use. The built-ins Painting, Retouch, Develop and Compact
  (panels as icons) are on Alt+1 to Alt+4 (`ApplyLayout1` to `ApplyLayout4`) and cannot be deleted; the layout button
  at the right of the options strip saves, resets and manages them. Changing the panels while a layout is active
  updates it. `PanelLayoutSettings.Order` and `Visible` are applied.

## Settings the redesign added

Every new member is `{ get; init; }` with a default, so a settings file written before reads with defaults and the
positional constructors are unchanged (the modder builds `EditorSettings` positionally). A collection member reads a
missing value as empty.

| Record | Member | Default |
|---|---|---|
| `EditorSettings` | `Layouts`, `ActiveLayout` | empty (the four built-ins come from `LayoutLibrary`); `"Painting"` |
| `EditorSettings` | `LayerThumbnailSize` | `LayerThumbnailSize.Medium` |
| `EditorSettings` | `ShowContextBar` | true |
| `EditorSettings` | `RecentCommands` | empty, at most ten |
| `ViewSettings` | `Surround`, `CustomSurroundR`, `CustomSurroundG`, `CustomSurroundB` | `CanvasSurround.FollowTheme` |
| `ViewSettings` | `CheckerSize`, `PixelGrid` | `CheckerSize.Medium`; true |
| `PanelLayoutSettings` | `ActiveTabs` | empty (Layers is the active tab of the Layers and History group) |

The engine ports gained two renders with default bodies, so other implementers keep compiling:
`IDocumentSurface.RenderCompositeThumbnailAsync` (the Navigator) and `IDocumentDevelopPort.RenderThumbnailAsync` (the
develop preset grid). `.dfp` files gain `DevelopParameters.DisabledSections` only when a section is switched off, so
an existing file saves byte for byte.

## Upgrading a host that used ShowDevelop

Features are opt-in, which breaks a host written against the earlier options:

- `EditorSessionOptions.ShowDevelop`, `ImageEditorSession.ShowDevelop` and `ImageEditorWorkspace.ShowsDevelop` are
  gone. A host that showed everything sets `Features = EditorFeatures.All`; a host that set `ShowDevelop = false`
  lists the flags it wants, or uses `EditorFeatures.All & ~EditorFeatures.Develop` to keep what it had.
- `EditorMenuSource` takes the features as its third argument.
- The menus no longer hold Filter, Select ▸ Save Selection… or Select ▸ Load Selection…, and Distort and
  Perspective are in Edit after Free Transform, not in Layer ▸ Transform.
- `FakeEditorSettingsStore` (testing library) is `InMemoryEditorSettingsStore` (editor).

## Offscreen captures

An offscreen capture of the window (`Window.CaptureClient`) draws through a context that cannot hold the canvas's
GPU bitmap, so the canvas shows a bare checkerboard there. A host that captures, such as a visual-test harness, sets
`workspace.KeepPresentedFrameCopy = true` before the workspace is shown: the canvas then keeps a CPU copy of every
frame it shows and draws that copy in the capture. `HasPresentedFrameCopy` is true while the copy is of the current
frame size, which is when a capture shows the picture; a resize, a zoom or a panel sliding open makes it false until a
frame of the new size lands, so a harness waits for it after each such change. The copy costs one frame of memory
(about 8 MB at 1080p) and one copy per shown frame; live painting is the same with it on or off.

## Namespaces

| Namespace | Was | Holds |
|---|---|---|
| `Darkraise.Imaging.Editor` | `Darkfoto.Editor` | `ImageEditorSession`, `ImageEditorWorkspace`, `EditorHost`, `EditorSessionOptions`, `EditorFeatures`, `IEditorDocuments`, `IEditorSettingsStore` and `EditorSettings`, `EditorStatus`, `OperationTracker`, `ClipboardService`, the command registrars, free transform, inpainting, the rail, options bar and panel region |
| `Darkraise.Imaging.Editor.Canvas` | `Darkfoto.Editor.Canvas` | `EditorDocument` (was `DocumentWorkspace`), `CanvasControl`, rulers, guides, the zoom ladder |
| `Darkraise.Imaging.Editor.Controls` | `Darkfoto.Editor.Controls` | `ValueField`, `ValueFormat`, `CanvasFocus` |
| `Darkraise.Imaging.Editor.Develop` | `Darkfoto.Editor.Develop` | develop crop |
| `Darkraise.Imaging.Editor.Dialogs` | `Darkfoto.Editor.Dialogs` | the editing dialogs and `FormLayout` |
| `Darkraise.Imaging.Editor.Input` | `Darkfoto.Editor.Input` | `CommandId`, `CommandDispatcher`, `ShortcutTable`, `ShortcutResolver`, `ShortcutManager`, `KeyChordText` |
| `Darkraise.Imaging.Editor.Mvvm` | `Darkfoto.Editor.Mvvm` | `ObservableObject` |
| `Darkraise.Imaging.Editor.Panels` | `Darkfoto.Editor.Panels` | the panels and their view-models |
| `Darkraise.Imaging.Editor.Ports` | `Darkfoto.Editor.Ports` | `IDocumentSurface`, its sub-ports and their engine adapters |
| `Darkraise.Imaging.Editor.Tools` | `Darkfoto.Editor.Tools` | tool controllers, `ToolManager`, tool option view-models |

## Several workspaces

`new ImageEditorWorkspace(session, documents)` takes the documents that workspace shows; a tab-per-document host
passes a one-document list per tab. Each workspace owns its dispatcher (`workspace.Commands`), shortcuts, status
(`workspace.Status`), unavailable-command report and Export As (`workspace.ShowExportDialogAsync`); the host routes
keys and menus to the active tab's workspace. The session keeps what is application-wide: the features, the
selected tool, the tool options and selection mode (`session.ToolSelection`, loaded once when the session is
created and saved when it is disposed), the colours, the clipboard and the operation tracker.

`workspace.ActiveLayerId` is the Layers panel's target layer, the one the tools paint on: the one selected layer, or
null with no document, no selection or several layers selected.

## The open documents

`DocumentRegistry` is a ready `IEditorDocuments`: it keeps the order of a host's open documents, which one is
active (activating the new one before deactivating the old, so `Active` is always one of `Workspaces`), numbers
untitled documents (`NextUntitledTitle`), and closes them (`CloseAsync`, after an optional `BeforeClose` hook). A
host with one document per tab gives each tab a registry holding that one document. Add a document through
`DocumentAdoptionGuard.RegisterAsync(surface, () => { var doc = new EditorDocument(...); registry.Add(doc); return doc; })`:
if building or registering the `EditorDocument` throws, the guard closes the already-adopted document out of the
engine and rethrows the original exception, so no document is left open with nothing on screen.

## Warnings of an opened document

The editor does not open files, so it does not show what an open has to say either: `OpenedDocument.Warnings` has it, each
with a `Message` in words that a host passes to its own notice, such as `EditorHost.ReportWarning`. A document that names a
network path for its camera raw file always has one (`ImportWarningKind.DevelopSourceNotChecked`) until the host sets
`EngineOptions.CheckNetworkDevelopSources`; see "The raw file of a developed document" in the engine's README.

## A host's own file formats

A host decodes a flat image format the engine does not know by registering an `IImageCodec`
(`Darkraise.Imaging.Codecs`) in the registry it passes as `EngineOptions.Codecs`. Its `Format.Id` is a short
lower-case id (`"gi"`, `"ktex"`), never the id of a codec already registered unless it should replace it: of two
codecs for one id, the higher priority wins. The registry finds a codec by content: `Sniff(header)` sees the file's
first `SniffLength` bytes (at most 4,096); a weak signature overrides `SniffWithHint(header, extension)` instead,
which the registry asks, with the path's lower-case extension and its dot, only after every codec's `Sniff` has
missed. The open path then decodes through that codec into the document's tile store, which accepts any format
`PixelConverter` turns into `Bgra8` or `Bgra16`. A codec that throws anything but cancellation, a
`FileFormatException`, an `IOException` or an `OutOfMemoryException` fails the open with a `CodecFaultException` naming its format id.

```csharp
public sealed class GiCodec : IImageCodec
{
    public ImageFormatInfo Format { get; } = new("gi", "GI image", ["image/x-gi"], [".gi"]);
    public CodecCapabilities Capabilities => CodecCapabilities.Decode;
    public IReadOnlyList<PixelFormat> EncodeFormats => [];
    public MetadataSupport MetadataSupport => MetadataSupport.None;
    public int SniffLength => 4;
    public bool Sniff(ReadOnlySpan<byte> header) => header.StartsWith("gi\0\0"u8);
    public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken ct) { /* read the size; limits.CheckImage */ }
    public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken ct) { /* sink.Begin, then WriteRows */ }
    public void Encode(IEnumerable<EncodeFrame> frames, Stream output, EncoderOptions options, CancellationToken ct) =>
        throw new NotSupportedException();
}

var engine = EngineRuntime.Create(
    new EngineOptions { Codecs = CodecRegistry.CreateDefault().ToBuilder().Add(new GiCodec()).Build() }.UseWindowsImaging()
);
```

Export As lists JPEG, PNG, TIFF, GIF, WebP, AVIF, HEIC, JPEG XL, JPEG 2000, BMP, TGA, ICO, PNM and QOI, all of which
`CodecRegistry.CreateDefault()` encodes; a row is disabled where the host's registry holds no encoder for it.
`CodecRegistry.CreateDefault()` holds `WebPCodec`, so Export As offers the WebP row with no host codec. A host that
keeps its own WebP codec adds it above `CodecPriority.Default` (`ToBuilder().Add(codec, CodecPriority.Default + 1)`,
say): added at `CodecPriority.Default` as above, it loses to `WebPCodec`, because codecs of equal priority resolve in
the order they were added. A host whose registry has no codec that encodes `"webp"` gets the row as unsupported, with
`EngineOptions.WebPUnavailableNote` or a default note without one.

## Flattened pixels, and a save that writes a flattened copy

`surface.Export.FlattenToRgba8Async()` returns a `FlattenedImage(SizeI Size, byte[] Rgba)`: the document's
flattened picture as 8-bit straight RGBA in sRGB, through the same composite, colour and depth steps an export
runs, off the UI thread. A host that keeps its own file format encodes from it.

A host whose file is not a `.dfp` saves the layers in a `.dfp` beside it and the flattened picture in its own
file, in one save:

```csharp
var outcome = await surface.Save.SaveAsync(
    "texture.tex.dfp",
    new DfpSaveOptions
    {
        WriteFlattened = (image, ct) =>
        {
            byte[] encoded = MyEncoder.Encode(image);            // runs on the engine worker that runs the save
            if (encoded.Length > MyLimit)
                throw new SaveRefusedException("The texture is too large for the game."); // the save point stays
            WriteAllBytesAtomic("texture.tex", encoded);
            return Convert.ToHexString(SHA256.HashData(encoded)); // stored in the .dfp manifest as sourceFingerprint
        },
    },
    progress,
    ct
);
```

The callback runs after the revision is pinned and before the `.dfp` is written, so an edit that lands
meanwhile is in neither file and leaves the document dirty. It must not wait on the UI thread or on engine work
(a command, another save), because it holds a Background worker: ask any question (a lossy encoding, layers being
flattened) before calling `SaveAsync`. A `SaveRefusedException` or an
`IOException` from the callback is `SaveOutcome.Refused` with its message, a cancellation is
`SaveOutcome.Cancelled`, and the save point moves only after both writes succeed.

On open, the fingerprint the `.dfp` carries is `surface.SourceFingerprint` (and `EditorDocument.SourceFingerprint`);
a document opened from anything but such a `.dfp` has null, and a save with no callback writes none. A host
opens the `.dfp` through `IDocumentOpenPort` and may build its `EditorDocument` with `FilePath` set to the game
file: nothing in the editor assumes `FilePath` names the file the surface was read from.

## Recovery off

`new RecoveryOptions { Enabled = false }` on the `EngineOptions`: the engine creates no recovery store, locks no
session directory, takes no snapshot and runs no autosave timer. Saves are unaffected; `ScanAsync` returns
nothing, and `RecoverAsync` and `DiscardAsync` throw `InvalidOperationException` ("Recovery is disabled on this
engine."), since nothing can be recovered.
