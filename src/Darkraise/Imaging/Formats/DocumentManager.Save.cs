using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Scheduling;

namespace Darkraise.Imaging.Documents
{
    // The .dfp save path (doc 10 §Atomic & incremental save): runs on the Background lane so a save never
    // competes with interactive rendering or command dispatch for the Interactive/Refine lanes. The
    // revision is pinned for the write's whole lifetime (RenderDirector's precedent) — a concurrent
    // command's Publish must not free the tiles DfpWriter is still reading (use-after-free).
    public sealed partial class DocumentManager
    {
        /// <summary>
        /// Writes the document as a .dfp file off the calling thread, replacing <paramref name="path"/> only once the
        /// whole file is written. Await it before closing the document or disposing the engine: a save that has not
        /// started by then writes nothing.
        /// </summary>
        /// <exception cref="ObjectDisposedException">
        /// The document was closed, or the engine disposed, before the save started.
        /// </exception>
        public Task<SaveResult> SaveAsync(
            Document document,
            string path,
            DfpSaveOptions? options = null,
            IProgress<OperationProgress>? progress = null,
            CancellationToken ct = default
        )
        {
            ArgumentNullException.ThrowIfNull(document);
            ArgumentNullException.ThrowIfNull(path);
            var effective = options ?? new DfpSaveOptions();

            var tcs = new TaskCompletionSource<SaveResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            _runtime.Workers.Enqueue(
                EngineJob.FromAction(
                    JobLane.Background,
                    _ =>
                    {
                        DocumentRevision? pinned = null;
                        SaveResult result = default;
                        Exception? failure = null;
                        try
                        {
                            ct.ThrowIfCancellationRequested();
                            // Read before the pin: the store's head only moves forward, so the generation this
                            // call later stamps clean is never one a concurrent autosave wrote from an edit the
                            // pinned content does not hold.
                            int generation = _runtime.Recovery.HeadGeneration(document.Id);
                            pinned = document.Revisions.Pin(); // editing continues while this writes
                            // The host's flattened copy goes first (modder-adoption spec §3.2,
                            // D-MA10): it reads the same pinned revision the .dfp will hold, so an
                            // edit landing meanwhile is in neither file, and a throw here leaves
                            // the .dfp and the save point exactly as they were.
                            string? fingerprint = null;
                            if (effective.WriteFlattened is { } writeFlattened)
                            {
                                var flattened = new ExportService(_runtime.Codecs, _runtime.Color, _runtime.Text).FlattenToRgba8(
                                    pinned,
                                    ct
                                );
                                fingerprint = writeFlattened(flattened, ct);
                            }
                            var writer = new DfpWriter(_runtime.Store, _runtime.Color, _runtime.Text);
                            AtomicFile.Replace(
                                path,
                                file =>
                                    result = writer.Write(
                                        file,
                                        pinned,
                                        effective,
                                        document.UnknownNodes,
                                        fingerprint,
                                        progress,
                                        ct
                                    ),
                                AtomicWriteChannel.Save,
                                _runtime.SessionId // scope: only THIS engine's saves take its fault
                            );
                            document.History.MarkSaved(pinned);
                            _runtime.Recovery.NotifySaved(document.Id, generation);
                        }
                        catch (Exception ex)
                        {
                            failure = ex;
                        }
                        finally
                        {
                            // The release happens-before the awaiter observes completion, as in
                            // Document.ExecuteCoreAsync: a caller that closes the document once the save
                            // has ended must not find its tiles still pinned here.
                            try
                            {
                                pinned?.Release();
                            }
                            finally
                            {
                                if (failure is OperationCanceledException)
                                    tcs.TrySetCanceled(ct);
                                else if (failure is not null)
                                    tcs.TrySetException(failure);
                                else
                                    tcs.TrySetResult(result);
                            }
                        }
                    },
                    ex => tcs.TrySetException(ex)
                ),
                CancellationToken.None // WorkerPool skips a cancelled entry, and this job alone completes the task
            );
            return tcs.Task;
        }
    }
}
