using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Formats;

namespace Darkraise.Imaging.Editor;

public enum PasteFilesStatus : byte
{
    /// <summary>At least one file became a layer. Some of the others may still have failed.</summary>
    Pasted,

    /// <summary>Every file failed, or there were none — nothing reached the document.</summary>
    NothingPasted,

    /// <summary>The batch was cancelled part-way. Whatever had already landed stays landed.</summary>
    Canceled,
}

/// <summary>
/// What a files paste did, as counts rather than a per-file list: the caller's job is one status line,
/// and a message per file would overwrite itself before anyone read it.
/// </summary>
public sealed record PasteFilesOutcome(PasteFilesStatus Status, int Pasted, int Failed, string? FirstFailure, LayerId? LastLayer);

/// <summary>
/// FR-INT-01's files clause: a <c>CF_HDROP</c> paste imports each file the clipboard carried as a layer
/// on the active document.
///
/// <para>
/// <b>Why this exists beside <see cref="PlaceFileCommand"/> instead of calling it.</b> D27 stages the
/// clause: CF_HDROP files import as PLAIN RASTER layers in M1, and upgrade to placed layers in M2 when
/// FR-DOC-12 and FR-FILE-13 ship. That staging is load-bearing, not bookkeeping — a <c>PlacedLayer</c>
/// is refused today by <c>BrushStrokeSession</c> (no painting), <c>LayerThumbnailRenderer</c> (no
/// thumbnail), <c>ClipboardCodec</c> (no copy), <c>WandSelectCommand</c>, <c>ColorSampler</c>,
/// <c>ClearSelectionCommand</c>, <c>MaskCommands</c> and <c>HistogramService</c>. Closing the clause
/// through <see cref="PlaceLayerCommand"/> would hand a person a layer they cannot paint on, copy,
/// wand-select, mask or sample, showing a blank thumbnail. So this takes the DECODE half of
/// <see cref="IPlaceSourcePort"/> — the shared hardened path <c>PlacedSourceLoader</c> documents — and
/// adopts through <see cref="PasteLayerCommand"/>, which is the same adopt the IMAGE paste makes. A
/// pasted file and a pasted screenshot therefore agree on centring, depth matching and the
/// larger-than-canvas warning, because they are the same command.
/// </para>
///
/// <para>
/// <b>Ownership.</b> Each decode carries a single release that must happen after ITS OWN adopt: the
/// adopting revision AddRefs every tile, so this release is what leaves the document their sole owner,
/// and on a refused or faulted adopt the same release frees them outright. Hoisting it out of the loop
/// would leak every file but the last.
/// </para>
/// </summary>
/// <param name="needsDevelopMessage">
/// What a camera raw file reports instead of the engine's own sentence, for a host that hides Develop and so
/// cannot offer the step the engine's sentence names (spec §3.4). Null keeps the engine's.
/// </param>
/// <param name="sources">Decodes each dropped or pasted file into pixels the paste can adopt.</param>
/// <param name="operations">Shows the import in the status bar's progress cell when it runs long. Null shows nothing.</param>
public sealed class PasteFilesCommand(
    IPlaceSourcePort sources,
    OperationTracker? operations = null,
    string? needsDevelopMessage = null
)
{
    public async Task<PasteFilesOutcome> ExecuteAsync(
        IDocumentSurface document,
        ImmutableArray<string> paths,
        CancellationToken ct = default
    )
    {
        ArgumentNullException.ThrowIfNull(document);
        if (paths.IsDefaultOrEmpty)
            return new PasteFilesOutcome(PasteFilesStatus.NothingPasted, 0, 0, null, null);

        int pasted = 0;
        int failed = 0;
        string? firstFailure = null;
        LayerId? lastLayer = null;
        bool canceled = false;

        // Reverse-order using (cts then scope), matching PlaceFileCommand: scope.Dispose() marks
        // completion synchronously, so cts.Dispose() never races a still-live Cancel reaching an
        // already-disposed token.
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var scope = operations?.Begin(Label(paths.Length), cts, longRunning: false);

        // One Ctrl+V is one undo, however many files it carried. Opened only for a batch: a single
        // command already makes a single history entry, and bracketing it would add a node describing
        // nothing the person did not already see.
        using var group = paths.Length > 1 ? document.Edit.BeginHistoryGroup("Paste Files") : null;

        foreach (string path in paths)
        {
            try
            {
                var source = await sources.LoadAsync(path, scope?.Progress, cts.Token).ConfigureAwait(true);

                // See the ownership paragraph above: disposed on the way out of THIS iteration, never
                // before its own adopt returns.
                using (source)
                {
                    var command = new PasteLayerCommand(source.Surface, LayerNameFor(path));
                    var result = await document.Edit.ExecuteAsync(command, cts.Token).ConfigureAwait(true);

                    if (result.Failure is { } failure)
                    {
                        failed++;
                        firstFailure ??= failure.Message;
                    }
                    else
                    {
                        pasted++;
                        lastLayer = command.PastedLayerId ?? lastLayer;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Stops the batch where it is rather than carrying on through the rest. What already
                // landed stays landed: an undo entry the person can reject in one step is a better
                // answer than silently rolling back layers they watched appear.
                canceled = true;
                break;
            }
            catch (Exception ex) when (ex is FileFormatException or IOException or UnauthorizedAccessException)
            {
                // A folder, a .txt, or bytes that are not what the extension claims. The OTHER files
                // still land — discarding work that succeeded because something unrelated to it did not
                // would be the worse answer.
                failed++;
                firstFailure ??=
                    ex is NeedsDevelopException && needsDevelopMessage is not null ? needsDevelopMessage : ex.Message;
            }
        }

        var status = (pasted, canceled) switch
        {
            (> 0, true) => PasteFilesStatus.Canceled,
            (> 0, false) => PasteFilesStatus.Pasted,
            (_, true) => PasteFilesStatus.Canceled,
            _ => PasteFilesStatus.NothingPasted,
        };
        return new PasteFilesOutcome(status, pasted, failed, firstFailure, lastLayer);
    }

    private static string Label(int count) => count == 1 ? "Pasting a file" : $"Pasting {count} files";

    /// <summary>
    /// A file named <c>.png</c> has no stem, so the whole file name stands in rather than an empty layer
    /// name <see cref="PasteLayerCommand"/> would reject. Same rule as <see cref="PlaceFileCommand"/>'s.
    /// </summary>
    private static string LayerNameFor(string path)
    {
        string stem = System.IO.Path.GetFileNameWithoutExtension(path);
        return string.IsNullOrEmpty(stem) ? System.IO.Path.GetFileName(path) : stem;
    }
}
