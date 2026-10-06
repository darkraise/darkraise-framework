using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Transforms.Commands;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Imaging.Editor;

/// <summary>
/// The Image menu's commands: Image Size, Canvas Size, Crop, Reveal All, and the canvas rotations and flips
/// (doc 08). Each acts on the active document's edit port and needs no canvas, which is why the session
/// rather than a workspace owns them (editor spec §10.10).
/// </summary>
/// <param name="reportError">Image Size's failures, which open the Error dialog.</param>
/// <param name="report">Canvas Size's refusals, which go to the status line.</param>
public sealed class ImageCommandRegistrar(
    CommandDispatcher dispatcher,
    IEditorDocuments documents,
    Func<ContainerControl> dialogHost,
    Action<string> reportError,
    Action<string> report
)
{
    /// <summary>
    /// Every id this type brings to life. The test that walks it is what turns "we meant to register
    /// these" into "these are registered".
    /// </summary>
    public static readonly CommandId[] Registered =
    [
        CommandId.ImageSize,
        CommandId.Crop,
        CommandId.RevealAll,
        CommandId.RotateCanvas90Cw,
        CommandId.RotateCanvas90Ccw,
        CommandId.RotateCanvas180,
        CommandId.RotateCanvasArbitrary,
        CommandId.FlipCanvasHorizontal,
        CommandId.FlipCanvasVertical,
        CommandId.CanvasSize,
    ];

    public void Attach()
    {
        Bind(
            CommandId.ImageSize,
            () => ShowImageSizeDialogAsync(CancellationToken.None),
            HasActiveDocument
        );
        Bind(
            CommandId.Crop,
            CropToSelectionAsync,
            () =>
                documents.Active is { } workspace
                && workspace.Surface.Selection.SelectionBounds is not null
        );
        Bind(CommandId.RevealAll, RevealAllAsync, HasActiveDocument);
        Bind(
            CommandId.RotateCanvas90Cw,
            () => RotateCanvasAsync(RotationKind.Cw90),
            HasActiveDocument
        );
        Bind(
            CommandId.RotateCanvas90Ccw,
            () => RotateCanvasAsync(RotationKind.Ccw90),
            HasActiveDocument
        );
        Bind(
            CommandId.RotateCanvas180,
            () => RotateCanvasAsync(RotationKind.Half),
            HasActiveDocument
        );
        Bind(
            CommandId.RotateCanvasArbitrary,
            () => ShowRotateArbitraryDialogAsync(CancellationToken.None),
            HasActiveDocument
        );
        Bind(
            CommandId.FlipCanvasHorizontal,
            () => FlipCanvasAsync(FlipAxis.Horizontal),
            HasActiveDocument
        );
        Bind(
            CommandId.FlipCanvasVertical,
            () => FlipCanvasAsync(FlipAxis.Vertical),
            HasActiveDocument
        );
        // Greyed rather than reported, matching Image ▸ Image Size… directly above it in the same menu.
        // Greying is right for a state the person can already see and reporting is right for one they
        // cannot: "no picture is open" is self-evident from the window, which is why Edit ▸ Paste greys
        // on an empty clipboard while Cut and Copy report — nobody can see what the clipboard holds.
        Bind(CommandId.CanvasSize, ShowCanvasSizeAsync, HasActiveDocument);
    }

    private readonly List<CommandId> _bound = [];

    /// <summary>
    /// Releases only the ids <see cref="Attach"/> registered: an id a host held first was skipped by
    /// <see cref="Bind"/> and is the host's to release.
    /// </summary>
    public void Detach()
    {
        foreach (var id in _bound)
            dispatcher.Unregister(id);
        _bound.Clear();
    }

    /// <summary>
    /// Guarded the way every registrar guards its registrations: <see cref="CommandDispatcher.Register"/>
    /// throws on a duplicate id, and a half-attached registrar would leave the ids it reached routing here
    /// while the rest stayed dead.
    /// </summary>
    private void Bind(CommandId id, Func<Task> handler, Func<bool> canExecute)
    {
        if (dispatcher.IsRegistered(id))
            return;
        dispatcher.Register(id, handler, canExecute);
        _bound.Add(id);
    }

    private bool HasActiveDocument() => documents.Active is not null;

    // Image ▸ Image Size… (doc 08 §Image Size & resamplers). Reads the active document's CURRENT
    // pixel size and PPI at the moment the command runs, never at Build time, for the same reason
    // Export As… does — the active document changes across the window's lifetime. On OK,
    // ImageSizeDialog.ApplyAsync executes EVERY command ImageSizeViewModel.BuildCommands() returns,
    // in order: running only the first of a combined pixel-and-PPI edit's two commands would
    // silently discard the resolution change (this task's own review finding).
    private async Task ShowImageSizeDialogAsync(CancellationToken ct)
    {
        if (documents.Active is not { } workspace)
            return;

        var surface = workspace.Surface;
        var vm = new ImageSizeViewModel(
            surface.CanvasSize.Width,
            surface.CanvasSize.Height,
            surface.Ppi
        );
        await ImageSizeDialog
            .ShowAsync(dialogHost(), vm, surface.Edit, reportError, ct)
            .ConfigureAwait(true);
    }

    // Image ▸ Reveal All, Rotate Canvas (90 CW/CCW/180/Arbitrary), Flip Canvas (Horizontal/Vertical)
    // (doc 08 §Rotate & flip; §Crop tool for Reveal All). Six of the seven are one exact engine
    // command against the active document's edit port, no dialog involved — Rotate Canvas Arbitrary…
    // is the one that needs a value from the person, so it alone opens RotateArbitraryDialog first.
    private Task RotateCanvasAsync(RotationKind kind) =>
        documents.Active is { } workspace
            ? workspace.Surface.Edit.ExecuteAsync(new RotateCanvasCommand(kind))
            : Task.CompletedTask;

    private Task FlipCanvasAsync(FlipAxis axis) =>
        documents.Active is { } workspace
            ? workspace.Surface.Edit.ExecuteAsync(new FlipCanvasCommand(axis))
            : Task.CompletedTask;

    private Task RevealAllAsync() =>
        documents.Active is { } workspace
            ? workspace.Surface.Edit.ExecuteAsync(new RevealAllCommand())
            : Task.CompletedTask;

    // A cancelled prompt, or a zero-degree angle, issues no command — the same "no empty history
    // entry" rule ImageSizeDialog's own ApplyAsync follows for a no-op edit.
    private async Task ShowRotateArbitraryDialogAsync(CancellationToken ct)
    {
        if (documents.Active is not { } workspace)
            return;

        double? degrees = await RotateArbitraryDialog
            .AskAsync(dialogHost(), ct)
            .ConfigureAwait(true);
        if (degrees is not { } value || value == 0)
            return;

        await workspace
            .Surface.Edit.ExecuteAsync(new RotateCanvasCommand(RotationKind.Arbitrary, value), ct)
            .ConfigureAwait(true);
    }

    // Image ▸ Crop (FR-XFRM-01), bound in the menu since v0.4 and registered by nothing until
    // v0.13. Its Photoshop meaning, and its position directly above Reveal All — which is its
    // inverse — fix the semantics: crop the CANVAS to the current selection's bounds. That is also
    // why it needs a selection rather than a document: with nothing selected there is no rectangle
    // to crop to, and cropping to the whole canvas would be a no-op that spends a history entry and
    // reads as a bug.
    //
    // deletePixelsOutside is false, matching FR-XFRM-01's non-destructive clause ("canvas bounds
    // change; pixels outside retained"), so a later Reveal All can put back exactly what this took.
    private Task CropToSelectionAsync() =>
        documents.Active is { } workspace
        && workspace.Surface.Selection.SelectionBounds is { } bounds
            ? workspace.Surface.Edit.ExecuteAsync(
                new CropCommand(
                    new RectD(bounds.X, bounds.Y, bounds.Width, bounds.Height),
                    straightenDegrees: 0,
                    deletePixelsOutside: false,
                    ResampleFilter.Bicubic
                )
            )
            : Task.CompletedTask;

    private async Task ShowCanvasSizeAsync()
    {
        // Silent, not reported: the predicate on the registration is the authority, so a person reaching
        // this with nothing open is not possible through the menu. Mirrors ShowImageSizeDialogAsync above,
        // which keeps the same guard behind the same predicate.
        if (documents.Active is not { } workspace)
            return;

        var surface = workspace.Surface;
        var vm = new CanvasSizeViewModel(surface.CanvasSize.Width, surface.CanvasSize.Height);
        await CanvasSizeDialog
            .ShowAsync(dialogHost(), vm, surface.Edit, report, CancellationToken.None)
            .ConfigureAwait(true);
    }
}
