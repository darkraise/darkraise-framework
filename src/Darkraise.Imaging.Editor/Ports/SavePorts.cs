using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats.Dfp;

namespace Darkraise.Imaging.Editor.Ports;

/// <summary>
/// The outcome of asking for a save. Mirrors <see cref="StrokeStart"/>'s and
/// <see cref="SelectionResult"/>'s shape: a refusal rather than an exception, because a read-only path,
/// a full disk and a file locked by another process are all routine situations a person can act on, and
/// the status bar is the right place for them.
///
/// <para><b>Cancellation is a third state, not a kind of failure.</b> The close flow asks "was it
/// saved?" and must answer "no" without also telling the person something went wrong. Folding
/// cancellation into <see cref="Refused"/> would put an error dialog in front of someone who pressed
/// Escape at the file picker.</para>
/// </summary>
public readonly record struct SaveOutcome
{
    private SaveOutcome(bool isSaved, bool wasCancelled, long bytesWritten, string? refusalReason)
    {
        IsSaved = isSaved;
        WasCancelled = wasCancelled;
        BytesWritten = bytesWritten;
        RefusalReason = refusalReason;
    }

    public bool IsSaved { get; }
    public bool WasCancelled { get; }
    public long BytesWritten { get; }
    public string? RefusalReason { get; }

    public static SaveOutcome Saved(long bytesWritten) =>
        new(isSaved: true, wasCancelled: false, bytesWritten, refusalReason: null);

    public static SaveOutcome Refused(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return new SaveOutcome(false, false, 0, reason);
    }

    public static SaveOutcome Cancelled() => new(false, true, 0, null);
}

/// <summary>
/// One open document's save path (FR-FILE-01, FR-FILE-02). Asynchronous for the reason
/// <see cref="IDocumentSelectionPort"/> records for itself: DocumentManager.SaveAsync enqueues onto the
/// Background lane and completes its TaskCompletionSource from there, so an I/O failure arrives as a
/// FAULTED TASK and never as a throw at the call site. A synchronous signature could only ever have
/// reported "accepted".
/// </summary>
public interface IDocumentSavePort
{
    /// <summary>
    /// Writes the whole document to <paramref name="path"/> as .dfp. Never throws for an I/O failure —
    /// see <see cref="SaveOutcome"/>. Clearing the dirty flag is the ENGINE's job (History.MarkSaved,
    /// inside SaveAsync); no caller of this port may clear one itself.
    /// </summary>
    Task<SaveOutcome> SaveAsync(string path, IProgress<OperationProgress>? progress = null, CancellationToken ct = default);

    /// <summary>
    /// The same save with <paramref name="options"/> (modder-adoption spec §3.2): a flattened copy
    /// through <see cref="DfpSaveOptions.WriteFlattened"/>, and its fingerprint in the manifest. A
    /// <see cref="SaveRefusedException"/> from the callback is <see cref="SaveOutcome.Refused"/>, an
    /// <see cref="IOException"/> likewise, and a cancellation is <see cref="SaveOutcome.Cancelled"/>;
    /// the save point does not move on any of them. No parameter is optional, so a call with a null
    /// second argument still reaches the member above.
    /// </summary>
    Task<SaveOutcome> SaveAsync(
        string path,
        DfpSaveOptions options,
        IProgress<OperationProgress>? progress,
        CancellationToken ct
    );
}
