using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Vector;
// The Ops.Paint pair, not the same-named fill-layer types in Darkraise.Imaging.Documents.
using GradientSpec = Darkraise.Imaging.Ops.Paint.GradientSpec;

namespace Darkraise.Imaging.Editor.Testing.Fakes;

/// <summary>Mirrors the two engine contracts that matter: one live session per document, and a commit
/// that throws when no value was ever supplied.</summary>
public sealed class FakeScrubPort : IAdjustmentScrubPort
{
    public int BeginCount { get; private set; }
    public int UpdateCount { get; private set; }
    public int CommitCount { get; private set; }
    public int CancelCount { get; private set; }
    public int DisposeCount { get; private set; }
    public bool SessionActive { get; private set; }
    public LayerId LastLayer { get; private set; }
    public AdjustmentParameters? LastValue { get; private set; }

    /// <summary>Reaches the otherwise unreachable state of a live session that never took a value.</summary>
    public bool FailUpdates { get; set; }

    /// <summary>
    /// When true, <c>UpdateAsync</c> returns a <see cref="PendingUpdate"/>'s task instead of
    /// <see cref="Task.CompletedTask"/>, staying incomplete until the test calls
    /// <see cref="PendingUpdate.Complete"/> on it. Lets a test hold an EARLIER scrub's engine reply open
    /// while a LATER one is issued and resolved, then complete the held one out of order — reproducing
    /// the real engine's async round trip resolving out of issue order (task 9 fix round 1, finding 1),
    /// which nothing here can otherwise stage since every other path resolves synchronously.
    /// </summary>
    public bool GateUpdates { get; set; }

    private readonly List<PendingUpdate> _pendingUpdates = [];

    /// <summary>Every gated <c>UpdateAsync</c> call, in issue order, not yet completed.</summary>
    public IReadOnlyList<PendingUpdate> PendingUpdates => _pendingUpdates;

    /// <summary>One gated <c>UpdateAsync</c> call, held open until the test releases it.</summary>
    public sealed class PendingUpdate(AdjustmentParameters value)
    {
        private readonly TaskCompletionSource _completion = new();

        public AdjustmentParameters Value { get; } = value;

        internal Task Task => _completion.Task;

        /// <summary>Lets the held engine reply land — synchronously resumes whatever awaited it.</summary>
        public void Complete() => _completion.SetResult();
    }

    public Task<IAdjustmentScrubSession> BeginAsync(LayerId layer, CancellationToken ct = default)
    {
        if (SessionActive)
            throw new InvalidOperationException("an interactive session is already active");
        SessionActive = true;
        BeginCount++;
        LastLayer = layer;
        return Task.FromResult<IAdjustmentScrubSession>(new Session(this));
    }

    private sealed class Session(FakeScrubPort owner) : IAdjustmentScrubSession
    {
        private bool _hasValue;
        private bool _closed;

        public Task UpdateAsync(AdjustmentParameters value, CancellationToken ct = default)
        {
            if (owner.FailUpdates)
                throw new InvalidOperationException("update refused");
            _hasValue = true;
            owner.UpdateCount++;
            owner.LastValue = value;
            if (!owner.GateUpdates)
                return Task.CompletedTask;
            var pending = new PendingUpdate(value);
            owner._pendingUpdates.Add(pending);
            return pending.Task;
        }

        public Task<CommandResult> CommitAsync(CancellationToken ct = default)
        {
            if (!_hasValue)
                throw new InvalidOperationException("no interactive value to commit");
            Close();
            owner.CommitCount++;
            return Task.FromResult(CommandResult.Ok());
        }

        public Task CancelAsync()
        {
            Close();
            owner.CancelCount++;
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            owner.DisposeCount++;
            if (!_closed)
            {
                Close();
                owner.CancelCount++; // dispose-without-close rolls back, exactly like the engine
            }
            return ValueTask.CompletedTask;
        }

        private void Close()
        {
            _closed = true;
            owner.SessionActive = false;
        }
    }
}

public sealed class FakeHistogramPort : IHistogramPort
{
    public HistogramRequest? LastRequest { get; private set; }
    public bool PreviewQuality { get; set; }

    /// <summary>
    /// Every call, in order — the single guard the "never per drag sample" behavioural constraint needs:
    /// a per-step refresh would inflate this well past one call per selection change plus one per commit.
    /// </summary>
    public int ComputeCallCount { get; private set; }

    public Task<HistogramData> ComputeAsync(HistogramRequest request, CancellationToken ct = default)
    {
        LastRequest = request;
        ComputeCallCount++;
        return Task.FromResult(
            new HistogramData
            {
                Red = new int[256],
                Green = new int[256],
                Blue = new int[256],
                Luma = new int[256],
                PixelCount = 4096,
                IsPreviewQuality = PreviewQuality,
            }
        );
    }
}

/// <summary>
/// The layer-opacity half of the scrub seam. Logs the gesture as a sequence of strings rather than
/// counters, because what these tests assert is ORDER — begin, update, commit — and a session opened
/// but never closed is a leak that counters alone would not show.
/// </summary>
public sealed class FakeLayerScrubPort : ILayerScrubPort
{
    public List<string> Log { get; } = [];
    public int Opened { get; private set; }

    public ILayerOpacityScrubSession BeginOpacity(LayerId layer)
    {
        Opened++;
        Log.Add($"begin:{layer.Value}");
        return new Session(this);
    }

    private sealed class Session(FakeLayerScrubPort owner) : ILayerOpacityScrubSession
    {
        public Task UpdateAsync(float opacity, CancellationToken ct = default)
        {
            owner.Log.Add($"update:{opacity:0.00}");
            return Task.CompletedTask;
        }

        public Task<CommandResult> CommitAsync(CancellationToken ct = default)
        {
            owner.Log.Add("commit");
            return Task.FromResult(CommandResult.Ok());
        }

        public Task CancelAsync()
        {
            owner.Log.Add("cancel");
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

/// <summary>
/// The shape create/edit path. Logs the gesture as ordered strings rather than counters, because what
/// the controller tests assert is ORDER — begin, drag, commit — and a session opened but never closed
/// is a leak that counters alone would not show.
/// </summary>
/// <summary>
/// Records the ordered gesture log a gradient drag produces, so a controller test can assert the
/// SEQUENCE — begin, drags, commit — rather than only that something happened. A session begun and
/// never closed is a leak counters alone cannot see.
/// </summary>
public sealed class FakeGradientPort : IDocumentGradientPort
{
    public List<string> Log { get; } = [];

    public CommandResult Result { get; set; } = CommandResult.Ok();

    /// <summary>
    /// Holds the NEXT DragToAsync open until this completes, so a test can observe what a controller
    /// does with moves arriving while a preview is still in flight. Consumed once: the drag after it
    /// completes normally.
    /// </summary>
    public Task? HoldNextDrag { get; set; }

    public IGradientHandle BeginGradient(
        LayerId target,
        GradientSpec spec,
        GradientShape shape,
        bool reverse,
        bool dither,
        float opacity
    )
    {
        ArgumentNullException.ThrowIfNull(spec);
        Log.Add(
            $"begin:{shape}:{spec.ColorStops.Length}stops"
                + $"{(reverse ? ":rev" : string.Empty)}{(dither ? ":dither" : string.Empty)}"
                + $"@{opacity:0.##}"
        );
        return new Handle(this);
    }

    public IGradientHandle BeginGradient(
        LayerId target,
        GradientSpec spec,
        GradientShape shape,
        bool reverse,
        bool dither,
        float opacity,
        PaintTargetKind targetKind
    )
    {
        if (targetKind != PaintTargetKind.LayerPixels)
            Log.Add($"target:{targetKind}");
        return BeginGradient(target, spec, shape, reverse, dither, opacity);
    }

    private sealed class Handle(FakeGradientPort owner) : IGradientHandle
    {
        public Task DragToAsync(PointD startPoint, PointD endPoint, CancellationToken ct = default)
        {
            owner.Log.Add($"drag:{startPoint.X:0},{startPoint.Y:0}->{endPoint.X:0},{endPoint.Y:0}");
            if (owner.HoldNextDrag is { } gate)
            {
                owner.HoldNextDrag = null;
                return gate;
            }
            return Task.CompletedTask;
        }

        public Task<CommandResult> CommitAsync(CancellationToken ct = default)
        {
            owner.Log.Add("commit");
            return Task.FromResult(owner.Result);
        }

        public void Cancel() => owner.Log.Add("cancel");

        public ValueTask DisposeAsync()
        {
            owner.Log.Add("dispose");
            return ValueTask.CompletedTask;
        }
    }
}

public sealed class FakeShapePort : IDocumentShapePort
{
    public List<string> Log { get; } = [];

    /// <summary>What <see cref="BeginEdit"/> answers; defaults to starting a real handle.</summary>
    public ShapeEditRefusal EditRefusal { get; set; } = ShapeEditRefusal.None;

    public ShapeContent EditContent { get; set; } =
        new(
            new RectangleGeometry(new RectD(0, 0, 10, 10), 0),
            new SolidPaint(new ColorRgba(0, 0, 0, 255)),
            null,
            Matrix3x2D.Identity
        );

    public IShapeCreateHandle BeginCreate(ShapeCreateDescriptor descriptor, PointD anchor)
    {
        Log.Add($"begin:{descriptor.Kind}@{anchor.X:0},{anchor.Y:0}");
        return new CreateHandle(this);
    }

    public ShapeEditStart BeginEdit(LayerId layer)
    {
        if (EditRefusal != ShapeEditRefusal.None)
        {
            Log.Add($"edit-refused:{EditRefusal}");
            return ShapeEditStart.Refused(EditRefusal);
        }
        Log.Add($"edit:{layer.Value}");
        return ShapeEditStart.Started(new EditHandle(this));
    }

    private sealed class CreateHandle(FakeShapePort owner) : IShapeCreateHandle
    {
        public Task DragToAsync(PointD point, bool constrain, bool fromCentre, CancellationToken ct = default)
        {
            string mods = (constrain ? "c" : string.Empty) + (fromCentre ? "f" : string.Empty);
            owner.Log.Add($"drag:{point.X:0},{point.Y:0}{(mods.Length > 0 ? ":" + mods : string.Empty)}");
            return Task.CompletedTask;
        }

        public Task<CommandResult> CommitAsync(CancellationToken ct = default)
        {
            owner.Log.Add("commit");
            return Task.FromResult(CommandResult.Ok());
        }

        public void Cancel() => owner.Log.Add("cancel");

        public ValueTask DisposeAsync()
        {
            owner.Log.Add("dispose");
            return ValueTask.CompletedTask;
        }
    }

    private sealed class EditHandle(FakeShapePort owner) : IShapeEditHandle
    {
        public ShapeContent Content => owner.EditContent;

        public Task SetContentAsync(ShapeContent content, CancellationToken ct = default)
        {
            owner.EditContent = content;
            owner.Log.Add("set-content");
            return Task.CompletedTask;
        }

        public Task SetCornerRadiusAsync(double radius, CancellationToken ct = default)
        {
            owner.Log.Add($"radius:{radius:0}");
            return Task.CompletedTask;
        }

        public Task<CommandResult> CommitAsync(CancellationToken ct = default)
        {
            owner.Log.Add("commit");
            return Task.FromResult(CommandResult.Ok());
        }

        public void Cancel() => owner.Log.Add("cancel");

        public ValueTask DisposeAsync()
        {
            owner.Log.Add("dispose");
            return ValueTask.CompletedTask;
        }
    }
}
