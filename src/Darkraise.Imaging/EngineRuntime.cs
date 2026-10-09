using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Diagnostics;
using Darkraise.Imaging.Kernels;
using Darkraise.Imaging.Memory;
using Darkraise.Imaging.Scheduling;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging;

public sealed class EngineRuntime : IAsyncDisposable
{
    // Periodic hygiene cadence: coarser than AutosaveScheduler's 30 s granularity because a sweep does
    // directory-tree I/O across every session, not a per-document tick — frequent enough that a long-
    // running session's dead-litter accumulation still gets reclaimed well within a work day.
    private static readonly TimeSpan HygieneInterval = TimeSpan.FromMinutes(30);

    public EngineDiagnostics Diagnostics { get; }
    public MemoryManager Memory { get; }
    public string SessionId { get; }
    internal WorkerPool Workers { get; }
    internal TileStore Store { get; }
    internal ScratchFile Scratch { get; }
    internal Darkraise.Imaging.Gpu.ITileAccelerator? Accelerator { get; }
    public Documents.DocumentManager Documents { get; }
    public RecoveryManager Recovery { get; }
    internal Recovery.StorageHygiene Hygiene { get; }
    public ColorEngine Color { get; } = new();

    /// <summary>
    /// Where a document's chosen camera profile is looked up. Settable rather than constructed here
    /// because finding profiles means walking several thousand files under %ProgramData%, which is the
    /// shell's to schedule and not something every runtime should pay for on creation. Null until one
    /// is installed, and null is a working state: every profile identity then goes unresolved, so
    /// documents render through the camera's own matrix and say so.
    /// </summary>
    public Formats.Dcp.ICameraProfileResolver? CameraProfiles { get; set; }

    /// <summary>The camera raw decoder the host supplied (D-IM12), or null when it supplied none.</summary>
    public Formats.Raw.IRawDecoder? RawDecoder { get; }

    public string ApplicationName { get; }

    internal IReadOnlyList<Formats.IImageCodecPlugin> CodecPlugins { get; }

    /// <summary>The system codecs the host supplied (JPEG, TIFF, GIF), or null when it supplied none.</summary>
    public Formats.IImageCodecBackend? SystemCodecs { get; }

    /// <summary>The text backend the host supplied, or null when it supplied none.</summary>
    public Text.ITextBackend? Text { get; }

    /// <summary>Whether text layers render and can be edited in this runtime.</summary>
    public bool SupportsText => Text is not null;

    /// <summary>The font catalog the host supplied, or null when it supplied none.</summary>
    public Text.IFontCatalog? Fonts { get; }

    private readonly Timer _hygieneTimer;
    private int _disposed;

    private EngineRuntime(EngineOptions options)
    {
        ApplicationName = options.ApplicationName ?? ImagingProcess.ApplicationName;
        ApplicationPaths.Validate(ApplicationName);
        RawDecoder = options.RawDecoder;
        CodecPlugins = options.Codecs ?? [];
        SystemCodecs = options.SystemCodecs;
        Text = options.Text;
        Fonts = options.Fonts;
        Formats.CodecRegistry.Validate(CodecPlugins);
        SessionId = Guid.NewGuid().ToString("N")[..12];
        long budget = options.MemoryBudgetBytes ?? (long)(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes * 0.70);
        Memory = new MemoryManager(budget);
        Diagnostics = new EngineDiagnostics();
        var pool = new TileBufferPool(Memory);
        string scratchDirectory = options.ScratchDirectory ?? Path.GetTempPath();
        Scratch = new ScratchFile(scratchDirectory, SessionId, Memory, ApplicationName);
        pool.Scratch = Scratch;
        Store = new TileStore
        {
            Pool = pool,
            Interns = new UniformValueTable(),
            Memory = Memory,
            Diagnostics = Diagnostics,
        };
        Workers = new WorkerPool(options.WorkerThreads ?? Environment.ProcessorCount, ApplicationName);
        TileJobs.ConfigurePool(Workers);
        Documents = new Documents.DocumentManager(this);
        Recovery = new RecoveryManager(this, options.Recovery);
        Hygiene = new Recovery.StorageHygiene(Recovery.RecoveryRoot, scratchDirectory, options.Recovery, ApplicationName);
        Hygiene.StorageHealthChanged += Recovery.RaiseStorageHealth;
        // Queued onto the SAME background lane RecoveryManager's own snapshots use, not run inline:
        // a sweep walks the whole recovery tree (every session, not just this one), so running it
        // synchronously here would make Create's cost scale with how much OTHER sessions have left
        // behind. Our own session is always alive (the lock above is already held) by the time this
        // runs, so backgrounding it never risks the new session racing its own hygiene pass.
        EnqueueHygieneSweep();
        _hygieneTimer = new Timer(OnHygieneTimer, null, HygieneInterval, HygieneInterval);
        Accelerator =
            options.Gpu != GpuMode.Off && options.AcceleratorFactory is { } factory
                ? TryCreateAccelerator(factory, options.Gpu)
                : null;
    }

    public static EngineRuntime Create(EngineOptions options) => new(options);

    private void OnHygieneTimer(object? state) => EnqueueHygieneSweep();

    private void EnqueueHygieneSweep()
    {
        try
        {
            Workers.Enqueue(EngineJob.FromAction(JobLane.Background, _ => RunHygieneSweep()));
        }
        catch (ObjectDisposedException)
        {
            // engine is mid-teardown (Workers already disposed): nothing left to sweep for
        }
    }

    // Swallows everything: hygiene is best-effort housekeeping (doc 11 §Hygiene & caps), never a reason to
    // fail engine startup or a periodic tick — the hard-failure path for a genuinely full/failing disk is
    // ScratchStorageException, raised later from the first real write that actually hits it.
    private void RunHygieneSweep()
    {
        try
        {
            // Gated so this engine's own sweep and its own relaunch scan never probe session locks
            // concurrently; CheckLowDisk touches no locks, so it stays outside the gate.
            Recovery.RunSweepUnderProbeGate(Hygiene.Sweep);
            Hygiene.CheckLowDisk();
        }
        catch (Exception) { }
    }

    // Test seam: drives one hygiene pass synchronously and inline instead of waiting on the background
    // queue and the real 30-minute timer.
    internal void RunHygieneSweepForTests() => RunHygieneSweep();

    // One WIC imaging factory per runtime (doc 10 §WIC interop), created lazily on the first open so
    // engines that never decode a file pay no COM cost. The decoder is stateless over the factory.
    private readonly Lock _wicGate = new();
    private Formats.Wic.WicFactory? _wicFactory;
    private Formats.Wic.WicDecoder? _wicDecoder;

    private Formats.Clipboard.ClipboardCodec? _clipboard;
    private Formats.Export.ExportService? _export;

    // The one COM imaging factory this runtime will ever own, shared by the decoder and the clipboard
    // codec: DisposeAsync releases a single _wicFactory, so whichever consumer arrives first creates it
    // and the other reuses it. Caller must hold _wicGate.
    private Formats.Wic.WicFactory FactoryLocked() => _wicFactory ??= new Formats.Wic.WicFactory();

    internal Formats.Wic.WicDecoder WicDecoder
    {
        get
        {
            if (_wicDecoder is not null)
                return _wicDecoder;
            lock (_wicGate)
                return _wicDecoder ??= new Formats.Wic.WicDecoder(FactoryLocked());
        }
    }

    /// <summary>
    /// The PNG/DIBV5/DIB clipboard codec (doc 10 §Clipboard codec). Built lazily over this runtime's
    /// tile store and imaging factory — the codec's constructor is internal precisely so the runtime
    /// wires it up rather than app code. The Win32 clipboard open/set calls stay app-side (NFR-18).
    /// </summary>
    public Formats.Clipboard.ClipboardCodec Clipboard
    {
        get
        {
            if (_clipboard is not null)
                return _clipboard;
            lock (_wicGate)
                return _clipboard ??= new Formats.Clipboard.ClipboardCodec(FactoryLocked(), Store, Text);
        }
    }

    /// <summary>The runtime's export pipeline: PNG through the engine, JPEG and TIFF through <see cref="SystemCodecs"/>.</summary>
    public Formats.Export.ExportService Export
    {
        get
        {
            if (_export is not null)
                return _export;
            lock (_wicGate)
            {
                ObjectDisposedException.ThrowIf(_disposed != 0, this);
                return _export ??= new Formats.Export.ExportService(
                    SystemCodecs,
                    new Formats.Wic.WicEncoder(FactoryLocked()),
                    Color,
                    Text
                );
            }
        }
    }

    private Darkraise.Imaging.Gpu.ITileAccelerator? TryCreateAccelerator(
        Func<Darkraise.Imaging.Gpu.ITileAccelerator> factory,
        GpuMode mode
    )
    {
        try
        {
            return factory();
        }
        catch (Exception) when (mode != GpuMode.ForceOn)
        {
            Diagnostics.AddGpuFallbacks(1); // silent CPU fallback (doc 01 §Error handling)
            return null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        // IAsyncDisposable must tolerate a second call. Without this, WorkerPool.Dispose releases a
        // SemaphoreSlim it already disposed and the second pass throws ObjectDisposedException.
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        await Documents.CloseAllAsync().ConfigureAwait(false);
        _hygieneTimer.Dispose();
        Recovery.Shutdown(); // stop the autosave timer before Workers below: it enqueues onto the pool
        _wicFactory?.Dispose(); // release the COM imaging factory if any open ever created it
        Color.Dispose();
        Workers.Dispose();
        Accelerator?.Dispose();
        Scratch.Dispose();
        Store.Pool.Dispose();
    }
}
