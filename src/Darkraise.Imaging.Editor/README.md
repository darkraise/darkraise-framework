# Darkraise.Imaging.Editor

The embeddable image editor darkfoto is built on, moved into the framework (spec
`docs/superpowers/specs/2026-10-06-imaging-editor-design.md`): canvas and rulers, tool rail and tools, options bar,
the Layers, History, Properties, Color, Adjustments and Develop panels, free transform, content-aware fill, and the
New, Image Size, Canvas Size, Fill, Rotate, Gradient Editor and Export As dialogs. It references only .NET,
`Darkraise`, `Darkraise.Win32UI` and `Darkraise.Imaging`, and grants internals only to
`Darkraise.Imaging.Editor.Testing` and its own tests. A host's tests reach the editor's internal seams through
the testing library's drivers.

## Namespaces

| Namespace | Was | Holds |
|---|---|---|
| `Darkraise.Imaging.Editor` | `Darkfoto.Editor` | `ImageEditorSession`, `ImageEditorWorkspace`, `EditorHost`, `EditorSessionOptions`, `IEditorDocuments`, `IEditorSettingsStore` and `EditorSettings`, `EditorStatus`, `OperationTracker`, `ClipboardService`, the command registrars, free transform, inpainting, the rail, options bar and panel region |
| `Darkraise.Imaging.Editor.Canvas` | `Darkfoto.Editor.Canvas` | `EditorDocument` (was `DocumentWorkspace`), `CanvasControl`, rulers, guides, the zoom ladder |
| `Darkraise.Imaging.Editor.Controls` | `Darkfoto.Editor.Controls` | `ValueField`, `ValueFormat`, `CanvasFocus` |
| `Darkraise.Imaging.Editor.Develop` | `Darkfoto.Editor.Develop` | develop crop |
| `Darkraise.Imaging.Editor.Dialogs` | `Darkfoto.Editor.Dialogs` | the editing dialogs and `FormLayout` |
| `Darkraise.Imaging.Editor.Input` | `Darkfoto.Editor.Input` | `CommandId`, `CommandDispatcher`, `ShortcutTable`, `ShortcutResolver`, `ShortcutManager`, `KeyChordText` |
| `Darkraise.Imaging.Editor.Mvvm` | `Darkfoto.Editor.Mvvm` | `ObservableObject` |
| `Darkraise.Imaging.Editor.Panels` | `Darkfoto.Editor.Panels` | the panels and their view-models |
| `Darkraise.Imaging.Editor.Ports` | `Darkfoto.Editor.Ports` | `IDocumentSurface`, its sub-ports and their engine adapters |
| `Darkraise.Imaging.Editor.Tools` | `Darkfoto.Editor.Tools` | tool controllers, `ToolManager`, tool option view-models |

## A minimal host

The host owns the window, the document list and the document lifecycle (New, Open, Save, Close); the editor owns
the canvas, tools, panels and their commands. A session holds any number of workspaces; each takes its own document list (spec D-MA9).

```csharp
ImagingProcess.Configure("myapp"); // recovery root, scratch files and test hooks follow this name
var engine = EngineRuntime.Create(new EngineOptions
{
    Codecs = [new MyFormatCodecPlugin()],        // optional: the host's own formats (see below)
    Recovery = new RecoveryOptions { Enabled = false }, // optional: no autosave, no recovery store
});
var host = new EditorHost
{
    Settings = settings,            // IEditorSettingsStore over the host's settings file
    ReportError = ShowError,
    ReportWarning = ShowWarning,
    PickExportPath = PickExportPathAsync,
    DialogHost = () => window,
    PerformLayout = window.PerformLayout,
    FocusedControl = () => window.FocusedControl,
    IsModalOpen = () => window.Children.OfType<ModalDialog>().Any(d => d.IsOpen),
    Post = MessageLoop.BeginInvoke,
};
var session = ImageEditorSession.Create(
    engine,
    host,
    new EditorSessionOptions
    {
        Clipboard = new ClipboardService(new ClipboardInterop(() => windowHandle), new ClipboardCodecAdapter(engine)),
        DevelopPresets = new DevelopPresetStore(Path.Combine(appDataFolder, "Presets", "Develop")),
    }
);
var workspace = new ImageEditorWorkspace(session, documents); // IEditorDocuments: this workspace's documents and the active one
window.Add(workspace.CreateView());
documents.ActiveChanged += (_, _) => workspace.ActiveDocument = documents.Active;
window.PreviewKeyDown += workspace.TryHandleKey; // the editor never hooks a window itself (D-ED5)
```

darkfoto's `ShellWindowBuilder` is the full host: it docks the workspace's parts individually instead of
`CreateView()`, builds its menu from `EditorMenus.Build(workspace, shortcutText)` and registers its own commands on
`workspace.Commands`, and mirrors `workspace.Status` in its status bar.

## Several workspaces, Develop and menus

- **Several workspaces.** `new ImageEditorWorkspace(session, documents)` takes the documents that workspace
  shows; a tab-per-document host passes a one-document list per tab. Each workspace owns its dispatcher
  (`workspace.Commands`), shortcuts, status (`workspace.Status`), unavailable-command report and Export As
  (`workspace.ShowExportDialogAsync`); the host routes keys and menus to the active tab's workspace. The
  session keeps what is application-wide: the selected tool, the tool options and selection mode
  (`session.ToolSelection`, loaded once when the session is created and saved when it is disposed), the
  colours, the clipboard and the operation tracker.
- **Hiding Develop.** `new EditorSessionOptions { Clipboard = …, ShowDevelop = false }` needs no
  `DevelopPresets`: the workspaces build no Develop panel, switch, coordinator or commands, and a camera raw
  file pasted onto the canvas reports `ImageEditorWorkspace.DevelopHiddenRawMessage`. A host's own Open
  still meets `NeedsDevelopException` for a raw file and reports it.
- **Menus.** `EditorMenus.Build(workspace, shortcutText)` returns Edit, Image, Layer, Select, Filter, View and
  a `Panels` group (`EditorMenus.PanelsMenuText`) as `EditorMenuItem` trees; `EditorMenus.Project` makes the
  `Menu` controls and `EditorMenus.Refresh` re-reads enabled state, checks and the Layer Mask labels on every
  `AvailabilityChanged`. A row bound to a host command (Edit ▸ Preferences…) is enabled once the host
  registers that command on the workspace.

## The open documents

`DocumentRegistry` is a ready `IEditorDocuments`: it keeps the order of a host's open documents, which one is
active (activating the new one before deactivating the old, so `Active` is always one of `Workspaces`), numbers
untitled documents (`NextUntitledTitle`), and closes them (`CloseAsync`, after an optional `BeforeClose` hook). A
host with one document per tab gives each tab a registry holding that one document. Add a document through
`DocumentAdoptionGuard.RegisterAsync(surface, () => { var doc = new EditorDocument(...); registry.Add(doc); return doc; })`:
if building or registering the `EditorDocument` throws, the guard closes the already-adopted document out of the
engine and rethrows the original exception, so no document is left open with nothing on screen.

## A host's own file formats

A codec plug-in for a format the engine does not know sets `Format` to `FileFormat.Plugin`, overrides
`FormatId` with a short lower-case id (`"gi"`, `"ktex"`, never the name of a format the engine knows) and
overrides `Probe(header, extension)`: `header` is the file's leading bytes (at most 16) and `extension` the
path's extension in lower case with its dot, so a weak signature can lean on the extension. The registry asks
such plug-ins, in registration order, only after every built-in signature has missed; the catalogue lists each
one as its own `Plugin` row with its `PluginId`, and the open path decodes through the plug-in the probe named.
A plug-in for a named format (`FileFormat.WebP`) needs neither override. A plug-in whose Probe or Decode
throws anything but cancellation or a FileFormatException fails the open with a FileFormatException naming
its FormatId; its rows and probe results report CodecSource.Plugin.

```csharp
public sealed class GiCodecPlugin : IImageCodecPlugin
{
    public FileFormat Format => FileFormat.Plugin;
    public string FormatId => "gi";
    public ImmutableArray<string> Extensions { get; } = [".gi"];
    public bool AdvertisesEncode => false;
    public bool Probe(ReadOnlySpan<byte> header, string extension) =>
        header.StartsWith("gi\0\0"u8) && extension == ".gi";
    public void Decode(ReadOnlySpan<byte> file, IRasterSink sink, CancellationToken ct) { /* decode into the sink as BGRA8 */ }
}
```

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
