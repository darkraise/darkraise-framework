using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Transforms;

namespace Darkraise.Imaging.Editor.Testing.Fakes;

/// <summary>
/// A move/transform port that starts (or, with <see cref="NextRefusal"/> set, refuses) every gesture and
/// hands out a fresh <see cref="RecordingGestureHandle"/> per accepted call, so a controller test can
/// tell a cancelled gesture apart from the one that replaced it. Mirrors
/// <see cref="RecordingPaintPort"/>'s shape.
/// </summary>
public sealed class FakeTransformPort : IDocumentTransformPort
{
    public List<MoveSpec> Moves { get; } = [];
    public List<TransformSpec> Transforms { get; } = [];
    public List<RecordingGestureHandle> Handles { get; } = [];

    /// <summary>Consumed by the next Begin call, which refuses with it.</summary>
    public string? NextRefusal { get; set; }

    /// <summary>Consumed by the next started gesture, whose commit the engine then refuses with it.</summary>
    public string? NextCommitRefusal { get; set; }

    /// <summary>What <see cref="TransformSourceBounds"/> answers.</summary>
    public RectD? SourceBounds { get; set; } = new RectD(0, 0, 100, 50);

    /// <summary>
    /// What <see cref="HitTestTopmost"/> answers. Defaults to "nothing there," matching an empty canvas;
    /// a test assigns this to model whatever point-to-layer mapping its fixture needs, without touching
    /// the real engine's LayerHitTest.
    /// </summary>
    public Func<PointD, LayerId?> HitTest { get; set; } = _ => null;

    /// <summary>
    /// What <see cref="SupportsPerspective"/> and every started gesture answer for a layer target. A
    /// selection target always answers false, as the engine refuses perspective on floated pixels.
    /// </summary>
    public bool SupportsPerspectiveAnswer { get; set; } = true;

    public GestureStart BeginMove(MoveSpec spec)
    {
        Moves.Add(spec);
        return Start(SupportsPerspectiveAnswer);
    }

    public GestureStart BeginTransform(TransformSpec spec)
    {
        Transforms.Add(spec);
        return Start(SupportsPerspective(spec));
    }

    public bool SupportsPerspective(TransformSpec spec) =>
        !spec.SelectionPixels && SupportsPerspectiveAnswer;

    public RectD? TransformSourceBounds(TransformSpec spec) => SourceBounds;

    public LayerId? HitTestTopmost(PointD documentPoint) => HitTest(documentPoint);

    private GestureStart Start(bool supportsPerspective)
    {
        if (NextRefusal is { } reason)
        {
            NextRefusal = null;
            return GestureStart.Refused(reason);
        }
        var handle = new RecordingGestureHandle { CommitRefusal = NextCommitRefusal };
        NextCommitRefusal = null;
        Handles.Add(handle);
        return GestureStart.Started(handle, supportsPerspective);
    }
}

public sealed class RecordingGestureHandle : IGestureHandle
{
    public List<PointI> Deltas { get; } = [];
    public List<Matrix3x2D> Matrices { get; } = [];
    public List<QuadD> Corners { get; } = [];
    public int Commits { get; private set; }
    public int Cancels { get; private set; }
    public int Disposals { get; private set; }

    /// <summary>When set, <see cref="CommitAsync"/> answers a refusal carrying this message.</summary>
    public string? CommitRefusal { get; init; }

    public PointI LastDelta => Deltas.Count == 0 ? default : Deltas[^1];

    public void UpdateDelta(PointI delta) => Deltas.Add(delta);

    public void UpdateMatrix(in Matrix3x2D matrix) => Matrices.Add(matrix);

    public void UpdateCorners(in QuadD corners) => Corners.Add(corners);

    public Task<CommandResult> CommitAsync(CancellationToken ct = default)
    {
        Commits++;
        return Task.FromResult(
            CommitRefusal is { } reason
                ? CommandResult.Fail(new CommandFailure("refused", reason))
                : CommandResult.Ok()
        );
    }

    public void Cancel() => Cancels++;

    public void Dispose() => Disposals++;
}
