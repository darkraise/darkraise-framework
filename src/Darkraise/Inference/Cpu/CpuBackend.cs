using System.Runtime.CompilerServices;
using Darkraise.Inference.Compute;

namespace Darkraise.Inference.Cpu;

/// <summary>Runs graphs on the processor, with its own threads. Everything it does happens under one lock.</summary>
internal sealed unsafe class CpuBackend : IComputeBackend
{
    // More threads only wait for each other when there are few rows to share.
    private const int MaxGenerationThreads = 4;
    private const double UsableShareOfMemory = 0.6;

    // The backend whose host work the thread is in.
    [ThreadStatic]
    private static CpuBackend? t_hostWork;

    private readonly WorkerTeam _team;
    private readonly HashSet<CpuWeight> _weights = [];
    private readonly HashSet<CpuState> _states = [];
    private readonly HashSet<CpuPlan> _plans = [];
    private NativeBlock? _scratch;
    private bool _isDisposed;

    /// <param name="threads">The threads; 0 for two thirds of the logical processors.</param>
    /// <param name="generationThreads">The threads of plans with a few rows; 0 for four at most.</param>
    /// <param name="fallbackReason">The value of <see cref="ComputeDevice.FallbackReason"/>.</param>
    /// <param name="kernels">Null for the widest ones.</param>
    internal CpuBackend(int threads = 0, int generationThreads = 0, string? fallbackReason = null, CpuKernels? kernels = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(threads);
        ArgumentOutOfRangeException.ThrowIfNegative(generationThreads);
        threads = ThreadsOf(threads);
        GenerationThreads = Math.Min(threads, generationThreads == 0 ? MaxGenerationThreads : generationThreads);
        Kernels = kernels ?? CpuKernels.Best;
        Device = new ComputeDevice(CpuFeatures.Name, "CPU", CpuFeatures.Describe(Kernels.Tier, threads), fallbackReason);
        _team = new WorkerTeam(threads);
    }

    public ComputeDevice Device { get; }

    /// <summary>The threads that the setting <see cref="ModelLoadOptions.Threads"/> means.</summary>
    internal static int ThreadsOf(int setting) => setting > 0 ? setting : (int)Math.Max(1, Environment.ProcessorCount * 2L / 3);

    internal CpuKernels Kernels { get; }

    internal int GenerationThreads { get; }

    /// <summary>The threads. Whoever uses them holds <see cref="Gate"/>.</summary>
    internal WorkerTeam Team => _team;

    internal Lock Gate { get; } = new();

    /// <summary>The plan whose results the scratch memory holds.</summary>
    internal CpuPlan? LastRun { get; set; }

    public string? WhyTooLarge(IReadOnlyList<WeightRequest> weights, IReadOnlyList<StateRequest> states)
    {
        Int128 needed = 0;
        foreach (WeightRequest weight in weights)
            needed += CpuWeight.BytesOf(weight);
        foreach (StateRequest state in states)
            needed += CpuState.BytesOf(state);
        long all = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        long usable = (long)(all * UsableShareOfMemory);
        return needed <= usable
            ? null
            : string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"The model needs {Gibibytes((double)needed):F1} GiB of memory, but may use {Gibibytes(usable):F1} of the {Gibibytes(all):F1} GiB that this program can have."
            );
    }

    public IComputeWeight LoadWeight(WeightRequest request, IWeightSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        RequireSize(request.Name, request.Rows, request.Columns);
        using (Enter())
        {
            ObjectDisposedException.ThrowIf(_isDisposed, this);
            CpuWeight weight = CpuWeight.Load(request, source, this);
            _weights.Add(weight);
            return weight;
        }
    }

    public IComputeState CreateState(StateRequest request)
    {
        RequireSize(request.Name, request.Rows, request.Columns);
        if (request.Type is not (TensorType.F32 or TensorType.F16))
            throw new ArgumentException($"The state '{request.Name}' is {request.Type}; a state is F32 or F16.");
        using (Enter())
        {
            ObjectDisposedException.ThrowIf(_isDisposed, this);
            var state = new CpuState(request, this);
            _states.Add(state);
            return state;
        }
    }

    public void CopyRows(IComputeState state, ReadOnlySpan<RowCopy> copies)
    {
        using (Enter())
        {
            ObjectDisposedException.ThrowIf(_isDisposed, this);
            CpuState own = Own(state);
            int rows = own.Request.Rows;
            foreach (RowCopy copy in copies)
            {
                if (copy.Count < 0 || !IsInside(copy.Source, copy.Count, rows) || !IsInside(copy.Target, copy.Count, rows))
                    throw new ArgumentException($"{copy} is not inside the {rows} rows of the state '{own.Request.Name}'.");
            }

            foreach (RowCopy copy in copies)
            {
                long bytes = copy.Count * own.RowBytes;
                Buffer.MemoryCopy(own.Rows + copy.Source * own.RowBytes, own.Rows + copy.Target * own.RowBytes, bytes, bytes);
            }
        }
    }

    public IComputePlan Compile(
        ComputeGraph graph,
        IReadOnlyDictionary<string, IComputeWeight> weights,
        IReadOnlyDictionary<string, IComputeState> states
    )
    {
        graph.RequireBound(weights, states);
        using (Enter())
        {
            ObjectDisposedException.ThrowIf(_isDisposed, this);
            CpuPlan plan = new CpuPlanBuilder(this, graph, weights, states).Build();
            _plans.Add(plan);
            return plan;
        }
    }

    public void RunOnHost(int chunks, Action<int> body)
    {
        using (Enter())
        {
            ObjectDisposedException.ThrowIf(_isDisposed, this);
            HostWork work = new(this, body);
            _team.Run(chunks, _team.Threads, &RunChunk, Unsafe.AsPointer(ref work));
        }
    }

    public void Dispose()
    {
        using (Enter())
        {
            if (_isDisposed)
                return;
            _isDisposed = true;
            foreach (CpuPlan plan in _plans)
                plan.Release();
            foreach (CpuWeight weight in _weights)
                weight.Release();
            foreach (CpuState state in _states)
                state.Release();
            _scratch?.Dispose();
            _team.Dispose();
        }
    }

    /// <summary>Takes <see cref="Gate"/> until the scope is disposed.</summary>
    /// <exception cref="InvalidOperationException">
    /// The caller is work of <see cref="RunOnHost"/>, which holds the lock until all of it is done.
    /// </exception>
    internal Lock.Scope Enter() =>
        t_hostWork != this
            ? Gate.EnterScope()
            : throw new InvalidOperationException("Work that runs on the threads of a backend cannot use that backend.");

    internal CpuWeight Own(IComputeWeight weight)
    {
        ObjectDisposedException.ThrowIf(weight is CpuWeight { IsDisposed: true }, weight);
        return weight is CpuWeight own && _weights.Contains(own)
            ? own
            : throw new ArgumentException($"The weight '{weight.Request.Name}' was loaded by another backend.");
    }

    internal CpuState Own(IComputeState state)
    {
        ObjectDisposedException.ThrowIf(state is CpuState { IsDisposed: true }, state);
        return state is CpuState own && _states.Contains(own)
            ? own
            : throw new ArgumentException($"The state '{state.Request.Name}' was made by another backend.");
    }

    /// <summary>
    /// The memory for what lives within one run, which all plans share. It grows when a larger plan runs for the first time.
    /// </summary>
    internal byte* RequireScratch(long bytes)
    {
        if (_scratch is null || _scratch.Length < bytes)
        {
            _scratch?.Dispose();
            _scratch = null;
            _scratch = NativeBlock.Allocate(bytes, "the results of the nodes");
        }

        return _scratch.Pointer;
    }

    internal void Forget(CpuPlan plan)
    {
        _plans.Remove(plan);
        if (LastRun == plan)
            LastRun = null;
    }

    internal void Forget(CpuWeight weight) => _weights.Remove(weight);

    internal void Forget(CpuState state) => _states.Remove(state);

    private static void RequireSize(string name, int rows, int columns)
    {
        if (rows <= 0 || columns <= 0)
            throw new ArgumentException($"'{name}' has the size {rows} x {columns}.");
    }

    private static void RunChunk(void* arguments, int chunk, int thread)
    {
        ref readonly HostWork work = ref Unsafe.AsRef<HostWork>(arguments);
        CpuBackend? before = t_hostWork;
        t_hostWork = work.Backend;
        try
        {
            work.Body(chunk);
        }
        finally
        {
            t_hostWork = before;
        }
    }

    private static bool IsInside(int first, int count, int rows) => first >= 0 && first <= rows - count;

    private static double Gibibytes(double bytes) => bytes / (1L << 30);

    private readonly record struct HostWork(CpuBackend Backend, Action<int> Body);
}
