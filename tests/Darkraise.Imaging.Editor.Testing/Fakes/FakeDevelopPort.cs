using Darkraise.Imaging;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Formats.Dcp;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Editor.Testing.Fakes;

/// <summary>
/// A test double for <see cref="IDocumentDevelopPort"/> — the whole reason the port exists is that app
/// tests cannot build an engine Document to open a real develop session against.
/// </summary>
public sealed class FakeDevelopPort : IDocumentDevelopPort
{
    private readonly DevelopParameters _opened;

    public FakeDevelopPort(DevelopParameters? opened = null)
    {
        _opened = opened ?? DevelopParameters.Defaults;
        Current = _opened;
    }

    public DevelopParameters Current { get; private set; }

    /// <summary>The camera reading this fake reports; null, as for a rendered document, until set.</summary>
    public DevelopCameraReading? CameraReading { get; set; }

    /// <summary>The camera profiles this fake reports as matching the document's camera; empty, as for
    /// a rendered document or one with no matches, until set.</summary>
    public IReadOnlyList<CameraProfileInfo> CameraProfiles { get; set; } = [];

    /// <summary>
    /// Whether this fake reports a first entry into Develop; false (a re-entry, the safer default) until
    /// set. Defaulting to false rather than mirroring the real engine's own "freshly built state defaults
    /// to first-entry" behaviour is deliberate: most existing tests never set this and do not care about
    /// it, and a true default would make the panel's auto-select fire silently in every one of them that
    /// happens to also leave <see cref="Darkraise.Imaging.Develop.DevelopParameters.CameraProfileId"/> null
    /// with a non-empty <see cref="CameraProfiles"/> list -- opt in explicitly instead.
    /// </summary>
    public bool IsFirstDevelopEntry { get; set; }

    /// <summary>When set, <see cref="CommitAsync"/>'s outcome reports BaseChangedUnderEdits.</summary>
    public bool WarnBaseChanged { get; set; }

    /// <summary>When set, <see cref="CommitAsync"/>'s outcome reports BaseLayerEditsDiscarded.</summary>
    public bool WarnBaseLayerEditsDiscarded { get; set; }

    /// <summary>
    /// When set, <see cref="CommitAsync"/> throws <see cref="OperationCanceledException"/> — what the
    /// real adapter does when the tracker row's Cancel reaches the engine mid-commit, since
    /// <c>Document.CommitInteractiveAsync</c> waits on the write gate with the caller's token.
    /// </summary>
    public bool CancelNextCommit { get; set; }

    /// <summary>
    /// When set, <see cref="CommitAsync"/> returns <c>Committed: false</c>. A refusal is NOT an
    /// exception: <c>Document.ExecuteAsync</c> turns every ImagingException into a
    /// <c>CommandResult.Fail</c>, which the real adapter reports through this flag.
    /// </summary>
    public bool RefuseNextCommit { get; set; }

    /// <summary>When set, <see cref="CommitAsync"/> throws it — an unexpected failure, not a refusal.</summary>
    public Exception? CommitThrows { get; set; }

    /// <summary>
    /// When set, <see cref="CommitAsync"/> does not complete until <see cref="CompleteCommit"/> is
    /// called. A real bake re-renders the whole base layer and yields to the message loop while it does,
    /// so the shell can reach a SECOND press before the first has finished; this is how a test holds
    /// that window open on purpose.
    /// </summary>
    public bool HoldCommit { get; set; }

    /// <summary>True while a held commit has been asked for and has not been let go yet.</summary>
    public bool CommitIsPending => _commitGate is { Task.IsCompleted: false };

    private TaskCompletionSource<DevelopCommitOutcome>? _commitGate;

    /// <summary>Lets a held <see cref="CommitAsync"/> finish, with the outcome the flags above describe.</summary>
    public void CompleteCommit()
    {
        var gate = _commitGate ?? throw new InvalidOperationException("no held commit to complete");
        _commitGate = null;
        gate.SetResult(Outcome());
    }

    public int UpdateCount { get; private set; }

    public DevelopCompareMode CompareMode { get; private set; }

    /// <summary>How many times the compare mode was actually CHANGED — a no-op set does not count.</summary>
    public int CompareChangeCount { get; private set; }

    /// <summary>
    /// When set, <see cref="SetCompareAsync"/> does not complete until <see cref="CompleteCompare"/> is
    /// called — the compare equivalent of <see cref="HoldCommit"/>, and it exists for a sharper reason
    /// than symmetry. The real adapter awaits an engine post INSIDE the toggle
    /// (<c>DocumentDevelopPort.SetCompareAsync</c>) and the message loop runs under that await, so a
    /// pointer can reach a preset row while the toggle is suspended. Without a yield point here the fake
    /// completes synchronously and that window does not exist, which makes the ordering of the shell's
    /// own suppression untestable — a toggle that raised suppression only AFTER the compare picture went
    /// out would pass every case written against a synchronous fake.
    ///
    /// <para>Default false, so no existing case changes shape.</para>
    /// </summary>
    public bool HoldCompare { get; set; }

    /// <summary>True while a held <see cref="SetCompareAsync"/> is suspended and has not been let go.</summary>
    public bool CompareIsPending => _compareGate is { Task.IsCompleted: false };

    private TaskCompletionSource? _compareGate;

    /// <summary>Lets a held <see cref="SetCompareAsync"/> finish.</summary>
    public void CompleteCompare()
    {
        var gate = _compareGate ?? throw new InvalidOperationException("no held compare to complete");
        _compareGate = null;
        gate.SetResult();
    }

    public async Task SetCompareAsync(DevelopCompareMode mode)
    {
        if (mode == CompareMode)
            return;
        if (HoldCompare)
        {
            _compareGate = new TaskCompletionSource();
            await _compareGate.Task.ConfigureAwait(false);
        }
        // Written AFTER the await, as the real adapter writes it: the flag describes the composite, so
        // it must not run ahead of one. A test holding the gate is therefore sitting in exactly the state
        // the shipped code sits in mid-toggle.
        CompareMode = mode;
        CompareChangeCount++;
    }

    /// <summary>
    /// The parameters of the last <see cref="UpdateAsync"/>, or null when none has been made. Distinct
    /// from <see cref="Current"/>, which a <see cref="CancelAsync"/> rewinds to the opening record: a
    /// test asserting on what the panel POSTED needs the post itself, not the session's state after it.
    /// </summary>
    public DevelopParameters? LastUpdate { get; private set; }
    public int CommitCount { get; private set; }
    public int CancelCount { get; private set; }
    public int DisposeCount { get; private set; }
    public IProgress<double>? LastProgress { get; private set; }

    /// <summary>
    /// When set, the next <see cref="UpdateAsync"/> returns a task faulted with this exception instead
    /// of succeeding -- the same shape as <see cref="CommitThrows"/>, for the same reason: a coordinator
    /// or view-model test needs to arm a failure on a port that otherwise always succeeds. Neither
    /// <see cref="LastUpdate"/> nor <see cref="Current"/> is written on this path, matching the real
    /// adapter (<c>DocumentDevelopPort.UpdateAsync</c>), which only assigns <c>_current</c> after its
    /// own await succeeds.
    /// </summary>
    public Exception? UpdateThrows { get; set; }

    public Task UpdateAsync(DevelopParameters parameters)
    {
        UpdateCount++;
        if (UpdateThrows is { } ex)
            return Task.FromException(ex);
        LastUpdate = parameters;
        Current = parameters;
        return Task.CompletedTask;
    }

    public DevelopCrop Crop { get; set; } = new(0, new RectD(64, 128, 512, 384));

    public bool CropMode { get; set; }

    public SizeI OrientedSize { get; set; } = new(512, 384);

    public bool Recaptured { get; set; }

    public List<(DevelopCrop Crop, bool CropMode)> CropPosts { get; } = [];

    /// <summary>Thrown by the next <see cref="UpdateCropAsync"/>, as the engine does for a crop-mode
    /// square beyond the document limits.</summary>
    public Exception? UpdateCropThrows { get; set; }

    /// <summary>When set, <see cref="UpdateCropAsync"/> does not complete until <see cref="CompleteCropUpdate"/> is
    /// called, as the real adapter awaits an engine post: crop mode settles only once the canvas has its new
    /// size, and a test needs the window between the two. Several may be held; they are let go oldest first.</summary>
    public bool HoldCropUpdates { get; set; }

    /// <summary>True while a held <see cref="UpdateCropAsync"/> is suspended and has not been let go.</summary>
    public bool CropUpdateIsPending => _cropGates.Count > 0;

    private readonly Queue<TaskCompletionSource> _cropGates = new();

    /// <summary>Lets the oldest held <see cref="UpdateCropAsync"/> finish.</summary>
    public void CompleteCropUpdate()
    {
        if (!_cropGates.TryDequeue(out var gate))
            throw new InvalidOperationException("no held crop update to complete");
        gate.SetResult();
    }

    public async Task UpdateCropAsync(DevelopCrop crop, bool cropMode)
    {
        if (UpdateCropThrows is { } ex)
            throw ex;
        if (HoldCropUpdates)
        {
            var gate = new TaskCompletionSource();
            _cropGates.Enqueue(gate);
            await gate.Task.ConfigureAwait(false);
        }
        CropPosts.Add((crop, cropMode));
        Crop = crop;
        CropMode = cropMode;
    }

    /// <summary>Every mode <see cref="SetPreviewAsync"/> was given, in order.</summary>
    public List<SharpeningPreview> Previews { get; } = [];

    public Task SetPreviewAsync(SharpeningPreview mode)
    {
        Previews.Add(mode);
        return Task.CompletedTask;
    }

    public Task<DevelopCommitOutcome> CommitAsync(IProgress<double>? progress, CancellationToken ct)
    {
        CommitCount++;
        LastProgress = progress;
        if (CommitThrows is { } ex)
            return Task.FromException<DevelopCommitOutcome>(ex);
        if (CancelNextCommit)
            return Task.FromCanceled<DevelopCommitOutcome>(new CancellationToken(canceled: true));
        if (HoldCommit)
        {
            _commitGate = new TaskCompletionSource<DevelopCommitOutcome>();
            return _commitGate.Task;
        }
        return Task.FromResult(Outcome());
    }

    private DevelopCommitOutcome Outcome() => new(!RefuseNextCommit, WarnBaseChanged, WarnBaseLayerEditsDiscarded);

    public Task CancelAsync()
    {
        CancelCount++;
        Current = _opened;
        CompareMode = DevelopCompareMode.Off;
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        DisposeCount++;
        return ValueTask.CompletedTask;
    }
}
