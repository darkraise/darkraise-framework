using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Formats.Wic;
using Darkraise.Imaging.Scheduling;

namespace Darkraise.Imaging.Documents
{
    // The .dfp save path (doc 10 §Atomic & incremental save): runs on the Background lane so a save never
    // competes with interactive rendering or command dispatch for the Interactive/Refine lanes. The
    // revision is pinned for the write's whole lifetime (RenderDirector's precedent) — a concurrent
    // command's Publish must not free the tiles DfpWriter is still reading (use-after-free).
    public sealed partial class DocumentManager
    {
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
                        var pinned = document.Revisions.Pin(); // editing continues while this writes
                        // Captured now, not after the write: the store's head can only move forward from
                        // here on, so a generation this call later stamps clean is never one a concurrent
                        // autosave advanced to AFTER this save's content was already fixed by the pin.
                        int generation = _runtime.Recovery.HeadGeneration(document.Id);
                        try
                        {
                            SaveResult result;
                            using (var ms = new MemoryStream())
                            {
                                using (var wic = new WicFactory())
                                {
                                    var encoder = new WicEncoder(wic);
                                    // The host's flattened copy goes first (modder-adoption spec §3.2,
                                    // D-MA10): it reads the same pinned revision the .dfp will hold, so an
                                    // edit landing meanwhile is in neither file, and a throw here leaves
                                    // the .dfp and the save point exactly as they were.
                                    string? fingerprint = null;
                                    if (effective.WriteFlattened is { } writeFlattened)
                                    {
                                        var flattened = new ExportService(
                                            _runtime.SystemCodecs,
                                            encoder,
                                            _runtime.Color,
                                            _runtime.Text
                                        ).FlattenToRgba8(pinned, ct);
                                        fingerprint = writeFlattened(flattened, ct);
                                    }
                                    var writer = new DfpWriter(encoder, _runtime.Store, _runtime.Color, _runtime.Text);
                                    result = writer.Write(
                                        ms,
                                        pinned,
                                        effective,
                                        document.UnknownNodes,
                                        fingerprint,
                                        progress,
                                        ct
                                    );
                                }
                                AtomicFile.Replace(
                                    path,
                                    ms.GetBuffer().AsSpan(0, (int)ms.Length),
                                    AtomicWriteChannel.Save,
                                    _runtime.SessionId // scope: only THIS engine's saves take its fault
                                );
                            }
                            document.History.MarkSaved(pinned);
                            _runtime.Recovery.NotifySaved(document.Id, generation);
                            tcs.TrySetResult(result);
                        }
                        catch (OperationCanceledException)
                        {
                            tcs.TrySetCanceled(ct);
                        }
                        catch (Exception ex)
                        {
                            tcs.TrySetException(ex);
                        }
                        finally
                        {
                            pinned.Release();
                        }
                    }
                ),
                ct
            );
            return tcs.Task;
        }
    }
}
