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
the canvas, tools, panels and their commands. One session holds one workspace in this version.

```csharp
ImagingProcess.Configure("myapp"); // recovery root, scratch files and test hooks follow this name
var engine = EngineRuntime.Create(new EngineOptions());
var host = new EditorHost
{
    Documents = documents,          // IEditorDocuments: the open EditorDocuments and the active one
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
var workspace = new ImageEditorWorkspace(session);
window.Add(workspace.CreateView());
documents.ActiveChanged += (_, _) => workspace.ActiveDocument = documents.Active;
window.PreviewKeyDown += workspace.TryHandleKey; // the editor never hooks a window itself (D-ED5)
```

darkfoto's `ShellWindowBuilder` is the full host: it docks the workspace's parts individually instead of
`CreateView()`, builds its menu from `session.Commands`, and mirrors `session.Status` in its status bar.
