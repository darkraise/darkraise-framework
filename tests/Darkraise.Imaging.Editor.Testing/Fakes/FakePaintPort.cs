using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Editor.Testing.Fakes;

/// <summary>
/// A stub for every <see cref="IDocumentSurface"/> fake that has nothing to do with painting: refuses
/// every stroke with a clear reason and samples nothing, so a test exercising layers or history never
/// needs its own paint-port double.
/// </summary>
public sealed class FakePaintPort : IDocumentPaintPort
{
    public StrokeStart BeginStroke(StrokeSpec spec) =>
        StrokeStart.Refused("This fake surface does not support painting.");

    public ColorRgba? SampleColor(PointD documentPoint) => null;
}

public sealed class RecordingStrokeHandle : IStrokeHandle
{
    public List<PointD> Extended { get; } = [];
    public int Commits { get; private set; }
    public int Cancels { get; private set; }
    public int Disposals { get; private set; }

    /// <summary>
    /// When set, CommitAsync awaits this instead of completing immediately, so a test can hold a
    /// commit open — e.g. to exercise the pending-commit refusal path — then release it deterministically.
    /// </summary>
    public TaskCompletionSource<object?>? CommitGate { get; set; }

    /// <summary>When set, CommitAsync throws this after the gate (if any) releases.</summary>
    public Exception? CommitFault { get; set; }

    public void Extend(PointD documentPoint) => Extended.Add(documentPoint);

    public async Task CommitAsync(CancellationToken ct = default)
    {
        if (CommitGate is { } gate)
            await gate.Task;
        Commits++;
        if (CommitFault is { } fault)
            throw fault;
    }

    public void Cancel() => Cancels++;

    public void Dispose() => Disposals++;
}

/// <summary>
/// A paint port that starts (or, with <see cref="Refuse"/> set, refuses) every stroke and hands out a
/// fresh <see cref="RecordingStrokeHandle"/> per accepted call, so a controller test can tell a stroke
/// that got cancelled apart from the one that replaced it — the two are different objects even though
/// both came from the same port.
/// </summary>
public sealed class RecordingPaintPort : IDocumentPaintPort
{
    // Pre-seeded so `Handle` is always inspectable, including after a refusal that never starts one.
    public List<RecordingStrokeHandle> Handles { get; } = [new()];

    /// <summary>The handle from the most recent accepted stroke, or an untouched one before any exists.</summary>
    public RecordingStrokeHandle Handle => Handles[^1];

    public string? Refuse { get; set; }
    public int BeginCalls { get; private set; }
    public StrokeSpec? LastSpec { get; private set; }

    /// <summary>Value <see cref="SampleColor"/> returns next; null models an off-canvas sample.</summary>
    public ColorRgba? SampleNext { get; set; }
    public PointD? LastSamplePoint { get; private set; }

    public StrokeStart BeginStroke(StrokeSpec spec)
    {
        BeginCalls++;
        LastSpec = spec;
        if (Refuse is { } reason)
            return StrokeStart.Refused(reason);

        var handle = BeginCalls == 1 ? Handles[0] : new RecordingStrokeHandle();
        if (BeginCalls > 1)
            Handles.Add(handle);
        return StrokeStart.Started(handle);
    }

    public ColorRgba? SampleColor(PointD documentPoint)
    {
        LastSamplePoint = documentPoint;
        return SampleNext;
    }
}
