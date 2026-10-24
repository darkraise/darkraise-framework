using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Selections.Commands;

namespace Darkraise.Imaging.Editor;

/// <summary>
/// Registers the clipboard commands the menu bar and the shortcut table have been binding since the
/// shell was built, with nothing behind them.
///
/// <para>
/// <b>Why this type exists at all.</b> <c>Ctrl+X</c>, <c>Ctrl+C</c>, <c>Ctrl+Shift+C</c> and
/// <c>Ctrl+V</c> were bound in <see cref="ShortcutTable"/> and Edit ▸ Cut/Copy/Copy Merged/Paste were
/// bound in <c>MenuBarBuilder</c>, while nothing anywhere called
/// <see cref="CommandDispatcher.Register"/> for any of them — the same defect, and the same shape of
/// fix, that <see cref="SelectionCommandRegistrar"/> documents for the selection commands.
/// </para>
///
/// <para>
/// <b>Why <see cref="CommandId.Paste"/> carries a <c>canExecute</c> predicate, and why it asks
/// <see cref="ClipboardService.HasContent"/> rather than <see cref="ClipboardService.HasImage"/>.</b>
/// A clipboard holding copied FILES has something to paste — v0.10b closed FR-INT-01's files clause, so
/// those paths become layers — and gating on images would grey the row on a clipboard that is not empty.
/// The distinction predates the clause closing: while files were still refused, greying would have hidden
/// the sentence explaining the refusal, a dead Ctrl+V and the defect this type exists to remove. Both
/// readings point the same way, which is why the predicate did not have to change. Cut, Copy and Copy
/// Merged report their one precondition — a document — the way
/// <see cref="SelectionCommandRegistrar"/> reports its own.
/// </para>
///
/// <para>
/// <b>Why Copy Merged greys while a transform is live.</b> It composites the document's current
/// revision, and while a Free Transform, Distort or Perspective gesture is live that revision carries the
/// gesture's fast draft, so the copy would be the draft rather than the picture. Copy reads the layer's
/// own pixels, which the draft never touches, so it stays enabled.
/// </para>
/// </summary>
public sealed class ClipboardCommandRegistrar(
    CommandDispatcher dispatcher,
    ClipboardService clipboard,
    Func<IDocumentSurface?> getDocument,
    Func<LayerId?> getActiveLayer,
    Action<LayerId> selectLayer,
    Action<string> report,
    PasteFilesCommand? pasteFiles = null,
    Func<bool>? isTransformLive = null,
    Func<bool>? isQuickMask = null,
    Func<(DevelopParameters Parameters, DevelopCrop Crop)?>? developedValue = null,
    OperationTracker? operations = null
)
{
    internal const string DevelopedCopyOperation = "Developing for Copy Merged";

    internal static string CopyFromDevelopFailed(string reason) => $"Copy Merged from Develop failed: {reason.TrimEnd('.')}.";

    internal const string NoDocument = "Open a picture first.";
    internal const string NoLayer = "Select a layer first.";
    internal const string LayerLocked = "This layer's pixels are locked. Unlock the layer to cut from it.";
    internal const string ClipboardBusy = "The clipboard is in use by another program. Try again.";
    internal const string NothingToPaste = "There is nothing to paste.";

    internal Action<LayerId> SelectLayerForTest => selectLayer;

    /// <summary>
    /// The answer when this registrar was built WITHOUT its paste-files half, which the shipped shell
    /// never is. It keeps its own wording rather than falling back on <see cref="NothingToPaste"/>,
    /// because the clipboard is not empty in that state — it holds a file the person deliberately
    /// copied.
    /// </summary>
    internal const string FilesNotSupported = "Pasting files from the clipboard isn't supported yet. Open them instead.";

    private const string PastedLayerName = "Pasted Layer";

    /// <summary>
    /// Every id this type brings to life. The test that walks it is what turns "we meant to register
    /// these" into "these are registered".
    /// </summary>
    public static readonly CommandId[] Registered = [CommandId.Cut, CommandId.Copy, CommandId.CopyMerged, CommandId.Paste];

    public void Attach()
    {
        // With nothing selected Cut would clear the whole layer (D138); Copy copies it, which is harmless.
        // A missing document still reaches CutAsync, which reports it, as Paste's does.
        Bind(CommandId.Cut, CutAsync, () => getDocument()?.Selection.HasSelection ?? true);
        Bind(CommandId.Copy, () => CopyAsync(CopyMode.ActiveLayer));
        Bind(CommandId.CopyMerged, () => CopyAsync(CopyMode.Merged), () => !(isTransformLive?.Invoke() ?? false));
        // Paste asks HasContent rather than HasImage: see that method's remarks. A missing document is
        // reported rather than greyed, the way SelectionCommandRegistrar reports its own.
        Bind(CommandId.Paste, PasteAsync, clipboard.HasContent);
    }

    public void Detach()
    {
        foreach (var id in Registered)
            dispatcher.Unregister(id);
    }

    /// <summary>
    /// Guarded the way <see cref="SelectionCommandRegistrar"/> guards its own registrations:
    /// <see cref="CommandDispatcher.Register"/> throws on a duplicate id, and a half-attached registrar
    /// would leave the ids it had already reached routing here while the rest stayed dead.
    /// </summary>
    private void Bind(CommandId id, Func<Task> handler, Func<bool>? canExecute = null)
    {
        if (dispatcher.IsRegistered(id))
            return;
        // Quick Mask paints the selection rather than a layer, so nothing here has pixels to act on
        // (v0.34 D97).
        dispatcher.Register(id, handler, () => !(isQuickMask?.Invoke() ?? false) && (canExecute?.Invoke() ?? true));
    }

    private async Task CopyAsync(CopyMode mode)
    {
        if (getDocument() is not { } document)
        {
            report(NoDocument);
            return;
        }
        var layer = getActiveLayer();
        // Merged composites the whole tree and ignores the layer; ActiveLayer names one, and
        // ClipboardCodec.EncodeAsync rejects a null there with an ArgumentException, so the answer for
        // a person with nothing selected has to be decided here.
        if (mode == CopyMode.ActiveLayer && layer is null)
        {
            report(NoLayer);
            return;
        }
        // Inside Develop, Copy Merged copies what Develop shows (D134).
        if (mode == CopyMode.Merged && developedValue?.Invoke() is { } developed)
        {
            await CopyDevelopedAsync(document.Id, developed.Parameters, developed.Crop).ConfigureAwait(true);
            return;
        }
        await TryCopyAsync(document.Id, mode, layer).ConfigureAwait(true);
    }

    private async Task CopyDevelopedAsync(DocumentId document, DevelopParameters parameters, DevelopCrop crop)
    {
        using var cts = new CancellationTokenSource();
        using var scope = operations?.Begin(DevelopedCopyOperation, cts, longRunning: false);
        try
        {
            if (!await clipboard.CopyDevelopedAsync(document, parameters, crop, cts.Token).ConfigureAwait(true))
                report(ClipboardBusy);
        }
        catch (OperationCanceledException)
        {
            report(CopyFromDevelopFailed("it was cancelled"));
        }
        catch (Exception ex) when (ex is ImagingException or NotSupportedException or InvalidOperationException)
        {
            report(CopyFromDevelopFailed(ex.Message));
        }
    }

    private async Task CutAsync()
    {
        if (getDocument() is not { } document)
        {
            report(NoDocument);
            return;
        }
        // Read once and reused for both halves below: reading it again between the copy and the clear
        // could take the pixels from one layer and empty a different one.
        if (getActiveLayer() is not { } layer)
        {
            report(NoLayer);
            return;
        }

        // Checked BEFORE the clipboard is written, not left to the clear's own EnsureUnlocked: a Cut
        // that copied and then failed to clear would leave the pixels on the clipboard and the document
        // untouched, which is a Copy the person did not ask for. Cut happens whole or not at all.
        if (IsPixelLocked(document, layer))
        {
            report(LayerLocked);
            return;
        }

        // Copy first, and clear only if it succeeded: a refused or unwritten copy must never destroy
        // the pixels it failed to take.
        if (!await TryCopyAsync(document.Id, CopyMode.ActiveLayer, layer).ConfigureAwait(true))
            return;

        // One DocumentCommand, so one history entry — Cut is a single undoable step. A history group
        // would be inert here: HistoryLog.CloseGroup only coalesces when more than one record landed.
        var result = await document.Edit.ExecuteAsync(new ClearSelectionCommand(layer, "Cut")).ConfigureAwait(true);
        if (result.Failure is { } failure)
            report(failure.Message);
    }

    /// <summary>
    /// A row the panel does not carry reads as unlocked, which leaves the engine's own
    /// <c>EnsureUnlocked</c> as the authority; this only moves the refusal earlier for the case the
    /// shell can already see.
    /// </summary>
    private static bool IsPixelLocked(IDocumentSurface document, LayerId layer) =>
        document.Layers.Rows.FirstOrDefault(r => r.Id == layer) is { HasPixelLock: true };

    private async Task<bool> TryCopyAsync(DocumentId document, CopyMode mode, LayerId? layer)
    {
        try
        {
            if (await clipboard.CopyAsync(document, mode, layer, CancellationToken.None).ConfigureAwait(true))
                return true;
            report(ClipboardBusy);
        }
        catch (InvalidLayerOperationException ex)
        {
            // A layer the codec cannot lift must not look like a successful copy: the clipboard would
            // still hold whatever it held before, and the person would paste that believing it was
            // what they had just selected.
            report(ex.Message);
        }
        return false;
    }

    private async Task PasteAsync()
    {
        if (getDocument() is not { } document)
        {
            report(NoDocument);
            return;
        }

        ClipboardReadResult? read;
        try
        {
            read = await clipboard.TryReadAsync(CancellationToken.None).ConfigureAwait(true);
        }
        catch (FileFormatException ex)
        {
            report(ex.Message);
            return;
        }

        // TryReadAsync answers null for a clipboard that stayed busy through every retry AND for one
        // holding nothing, indistinguishably. Paste's own gate has already established there WAS
        // something a moment ago, so "nothing to paste" would be the false half of that pair; a
        // clipboard that advertised content and then would not yield it is the true one.
        if (read is null)
        {
            report(ClipboardBusy);
            return;
        }

        // Disposed on the way out of this scope, never before the execute call: the command AddRefs the
        // adopted tiles as it publishes its revision, and this release is what leaves the layer tree
        // their sole owner (ClipboardCodec's ClipboardDecodeResult ownership contract).
        using (read)
        {
            // CF_HDROP is the only read that arrives with no surface; the codec passes its paths through
            // undecoded on purpose. An image read can carry paths too, so the branch is on the surface.
            if (read.Decoded.Surface is null)
            {
                if (read.FilePaths.IsDefaultOrEmpty)
                {
                    report(NothingToPaste);
                    return;
                }
                await PasteFilesAsync(document, read.FilePaths).ConfigureAwait(true);
                return;
            }

            var command = new PasteLayerCommand(read.Decoded.Surface, PastedLayerName);
            var result = await document.Edit.ExecuteAsync(command).ConfigureAwait(true);
            if (result.Failure is { } failure)
            {
                report(failure.Message);
                return;
            }

            // A DocumentRevision has no active-layer concept, so the shell's own notion of the active
            // layer is what has to follow the paste — otherwise the next brush stroke lands on whatever
            // was selected before.
            if (command.PastedLayerId is { } pasted)
                selectLayer(pasted);
        }
    }

    /// <summary>
    /// FR-INT-01's files clause. Reports NOTHING on a clean paste, the way an image paste does: the new
    /// layers are the answer, and a status line confirming what the person can already see is noise.
    /// A partial batch gets ONE sentence rather than a message per file, which would overwrite itself
    /// before anyone read it.
    /// </summary>
    private async Task PasteFilesAsync(IDocumentSurface document, ImmutableArray<string> paths)
    {
        if (pasteFiles is null)
        {
            report(FilesNotSupported);
            return;
        }

        var outcome = await pasteFiles.ExecuteAsync(document, paths, CancellationToken.None).ConfigureAwait(true);

        if (outcome.LastLayer is { } landed)
            selectLayer(landed);

        // Cancelled is deliberately silent: the person cancelled it, so they already know.
        if (outcome.Failed == 0)
            return;

        report(
            outcome.Pasted == 0
                ? outcome.FirstFailure ?? FilesNotSupported
                : $"Pasted {outcome.Pasted} of {outcome.Pasted + outcome.Failed} files. " + outcome.FirstFailure
        );
    }
}
