using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint.Inpainting;

namespace Darkraise.Imaging.Editor;

/// <summary>
/// Runs content-aware fills (FR-TOOL-10) and spot heals (FR-TOOL-08) as long operations, one at a time
/// per document in the order they were asked for, so the Fill row can grey while one runs and a close
/// can wait for one to release its pinned revision before the engine closes the document (v0.29 spec
/// §3.3). One at a time because each pins the revision current when it starts: two in flight together
/// would both pin the same picture, and the second to commit would be refused for the first's change.
/// UI-thread only.
/// </summary>
public sealed class InpaintRunner(OperationTracker operations, Action<string> report)
{
    private sealed class Job(
        string name,
        Func<
            IInpaintPort,
            IProgress<OperationProgress>?,
            CancellationToken,
            Task<CommandResult>
        > run
    )
    {
        public string Name { get; } = name;

        public Func<
            IInpaintPort,
            IProgress<OperationProgress>?,
            CancellationToken,
            Task<CommandResult>
        > Run { get; } = run;

        public CancellationTokenSource Cts { get; } = new();

        public TaskCompletionSource<bool> Landed { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        // The engine's own task. It completes on the thread pool once the pin is released, so a close can
        // wait for it even after the UI loop has stopped, which the runner's continuation cannot.
        public Task Engine { get; set; } = Task.CompletedTask;
    }

    private sealed class Lane
    {
        public Queue<Job> Waiting { get; } = new();
        public Job? Running { get; set; }
    }

    private readonly Dictionary<DocumentId, Lane> _lanes = [];

    public event Action? Changed;

    public bool IsRunning(DocumentId id) => _lanes.ContainsKey(id);

    /// <summary>
    /// Starts a fill, or does nothing while the document already has work queued: the Fill row is greyed
    /// then, and a second fill of the same selection would only be refused. Completes with whether the
    /// fill landed.
    /// </summary>
    public Task<bool> StartFillAsync(EditorDocument workspace, ContentAwareFillRequest request)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(request);
        if (_lanes.ContainsKey(workspace.Surface.Id))
            return Task.FromResult(false);
        return Enqueue(
            workspace,
            new Job("Content-Aware Fill", (port, p, ct) => port.FillAsync(request, p, ct))
        );
    }

    /// <summary>Queues a heal behind whatever the document already has. Completes with whether it landed.</summary>
    public Task<bool> HealAsync(EditorDocument workspace, SpotHealRequest request)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(request);
        return Enqueue(
            workspace,
            new Job("Spot Healing", (port, p, ct) => port.HealAsync(request, p, ct))
        );
    }

    public Task CancelAndWaitAsync(DocumentId id) =>
        _lanes.TryGetValue(id, out var lane) ? CancelAndWaitAsync(lane) : Task.CompletedTask;

    // Snapshotted on the caller's thread: after the first await this runs on the thread pool, where the
    // dictionary is not safe to read.
    public Task CancelAllAndWaitAsync() =>
        Task.WhenAll(_lanes.Values.ToList().Select(CancelAndWaitAsync));

    private static async Task CancelAndWaitAsync(Lane lane)
    {
        // The waiting jobs never started, so there is nothing of theirs to wait for: drop them here, on
        // the caller's thread, before the running job's end could hand the lane its next one.
        while (lane.Waiting.TryDequeue(out var waiting))
        {
            waiting.Landed.TrySetResult(false);
            waiting.Cts.Dispose();
        }
        if (lane.Running is not { } running)
            return;
        await running.Cts.CancelAsync().ConfigureAwait(false);
        try
        {
            await running.Engine.ConfigureAwait(false);
        }
        catch (Exception)
        {
            // The runner reports the outcome; a close only needs the pin released.
        }
    }

    private Task<bool> Enqueue(EditorDocument workspace, Job job)
    {
        var id = workspace.Surface.Id;
        if (!_lanes.TryGetValue(id, out var lane))
        {
            lane = new Lane();
            // Registered before announcing, so the menu refresh the announcement triggers already greys Fill.
            _lanes[id] = lane;
            lane.Waiting.Enqueue(job);
            Changed?.Invoke();
            _ = DrainAsync(workspace, id, lane);
        }
        else
            lane.Waiting.Enqueue(job);
        return job.Landed.Task;
    }

    private async Task DrainAsync(EditorDocument workspace, DocumentId id, Lane lane)
    {
        while (lane.Waiting.TryDequeue(out var job))
        {
            lane.Running = job;
            bool landed = await RunAsync(workspace, job).ConfigureAwait(true);
            lane.Running = null;
            job.Cts.Dispose();
            job.Landed.TrySetResult(landed);
        }
        if (_lanes.TryGetValue(id, out var current) && ReferenceEquals(current, lane))
            _lanes.Remove(id);
        Changed?.Invoke();
    }

    internal const string TightSelectionMessage =
        "There is no room inside the selection to sample from. Enlarge the selection or deselect.";

    /// <summary>
    /// The engine's own words, except where it cannot know the cause (v0.32, B4): "nothing around the
    /// spot" inside a selection means the selection left no room to sample, which only the shell can say.
    /// </summary>
    private static string? Describe(EditorDocument workspace, CommandFailure? failure) =>
        failure is { Code: "NothingToSample" } && workspace.Surface.Selection.HasSelection
            ? TightSelectionMessage
            : failure?.Message;

    private async Task<bool> RunAsync(EditorDocument workspace, Job job)
    {
        try
        {
            using var scope = operations.Begin(job.Name, job.Cts, longRunning: true);
            var engine = job.Run(workspace.Surface.Inpaint, scope.Progress, job.Cts.Token);
            job.Engine = engine;
            var result = await engine.ConfigureAwait(true);
            if (!result.Succeeded)
                report(Describe(workspace, result.Failure) ?? $"{job.Name} could not be applied.");
            return result.Succeeded;
        }
        catch (OperationCanceledException)
        {
            report($"{job.Name} was cancelled.");
        }
        catch (Exception ex)
        {
            // The shell starts this without awaiting it, so a fault left here would surface only as an
            // unobserved task exception, long after the progress cell had quietly vanished.
            report(ex.Message);
        }
        return false;
    }
}
