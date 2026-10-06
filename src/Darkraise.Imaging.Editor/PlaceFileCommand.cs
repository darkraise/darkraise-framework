using System.Collections.Immutable;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;

namespace Darkraise.Imaging.Editor;

public enum PlaceFileStatus : byte
{
    Placed,

    /// <summary>Place needs somewhere to place into; there was no active document.</summary>
    NoDocument,

    /// <summary>The engine declined the command — a layer limit, or a document closed mid-flight.</summary>
    Rejected,
    Canceled,
    Failed,
}

/// <summary>
/// The single observable result of Place. Every way a place can end short of a new layer — no document,
/// an engine refusal, cancellation, an unreadable file — surfaces here rather than as an exception the
/// caller has to re-classify, matching <see cref="OpenRouter.OpenAsync"/>.
/// </summary>
public sealed record PlaceFileOutcome
{
    private PlaceFileOutcome(PlaceFileStatus status, string path)
    {
        Status = status;
        Path = path;
    }

    public PlaceFileStatus Status { get; }
    public string Path { get; }
    public string? LayerName { get; private init; }
    public ImmutableArray<ImportWarning> Warnings { get; private init; } = [];
    public CommandFailure? Failure { get; private init; }
    public Exception? Error { get; private init; }

    public static PlaceFileOutcome Placed(
        string path,
        string layerName,
        ImmutableArray<ImportWarning> warnings
    ) => new(PlaceFileStatus.Placed, path) { LayerName = layerName, Warnings = warnings };

    public static PlaceFileOutcome NoDocument(string path) => new(PlaceFileStatus.NoDocument, path);

    public static PlaceFileOutcome Rejected(string path, CommandFailure failure) =>
        new(PlaceFileStatus.Rejected, path) { Failure = failure };

    public static PlaceFileOutcome Canceled(string path) => new(PlaceFileStatus.Canceled, path);

    public static PlaceFileOutcome Failed(string path, Exception error) =>
        new(PlaceFileStatus.Failed, path) { Error = error };
}

/// <summary>
/// FR-FILE-13 Place: decodes a file and adopts it as a placed layer on the active document, centred and
/// fitted by the engine command. FR-ENG-07's progress/cancellation contract is threaded through an
/// <see cref="OperationTracker"/> scope, the shape <c>NewFromClipboardCommand</c> (S7-13) established.
/// Nothing in <c>src/</c> constructs this type — the menu item and the canvas drop that would call it
/// are D1 and D2 work — so Place, its progress and its tracker-driven cancel are not reachable in a
/// running application yet.
/// </summary>
public sealed class PlaceFileCommand(
    IPlaceSourcePort places,
    IEditorDocuments registry,
    OperationTracker? operations = null
)
{
    public async Task<PlaceFileOutcome> ExecuteAsync(string path, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        // Captured once, before the decode, and deliberately never re-read: the user aimed at the
        // document that was active when they asked, so a decode long enough for them to switch tabs must
        // not redirect the placement to wherever they happen to be looking when it finishes. The one case
        // that genuinely cannot proceed — the aimed-at document closing meanwhile — comes back from the
        // adopt as a refusal rather than landing in the wrong document.
        var active = registry.Active;
        if (active is null)
            return PlaceFileOutcome.NoDocument(path);

        string layerName = LayerNameFor(path);

        // Reverse-order using (cts then scope), matching NewFromClipboardCommand: scope.Dispose() runs
        // first and marks completion synchronously (OperationTracker.Complete), so cts.Dispose() below
        // never races a still-live Cancel reaching an already-disposed token. longRunning stays false: a
        // fast place must never flash a progress row, and that flag only skips the 500 ms surface delay
        // — it is not a claim that Place is expected to be short.
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var scope = operations?.Begin($"Placing {layerName}", cts, longRunning: false);

        try
        {
            var source = await places
                .LoadAsync(path, scope?.Progress, cts.Token)
                .ConfigureAwait(true);

            // Disposed on the way out of this scope and never before the adopt returns. The adopting
            // revision AddRefs every tile while the command runs, so this release is what leaves the
            // document their sole owner; on a refused, cancelled or faulted adopt nothing AddRef'd them
            // and the same release frees them outright. Structural rather than a step on the success
            // path, because a leak and a use-after-free are both invisible until much later
            // (PlacedSourceResult's ownership contract).
            using (source)
            {
                var result = await places
                    .PlaceAsync(active.Surface, source.Surface, layerName, cts.Token)
                    .ConfigureAwait(true);

                return result.Succeeded
                    ? PlaceFileOutcome.Placed(path, layerName, source.Warnings)
                    : PlaceFileOutcome.Rejected(path, result.Failure!);
            }
        }
        catch (OperationCanceledException)
        {
            return PlaceFileOutcome.Canceled(path);
        }
        catch (Exception ex)
            when (ex is FileFormatException or IOException or UnauthorizedAccessException)
        {
            return PlaceFileOutcome.Failed(path, ex);
        }
    }

    /// <summary>
    /// A file named <c>.png</c> has no stem, so the whole file name stands in rather than an empty layer
    /// name the engine command would reject.
    /// </summary>
    private static string LayerNameFor(string path)
    {
        string stem = System.IO.Path.GetFileNameWithoutExtension(path);
        return string.IsNullOrEmpty(stem) ? System.IO.Path.GetFileName(path) : stem;
    }
}
