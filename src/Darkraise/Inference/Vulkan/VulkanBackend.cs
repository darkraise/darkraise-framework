using Darkraise.Inference.Compute;
using Darkraise.Inference.Vulkan.Device;
using Darkraise.Inference.Vulkan.Native;
using Darkraise.Inference.Vulkan.Plans;

namespace Darkraise.Inference.Vulkan;

/// <summary>Runs graphs on a graphics card. Everything it does happens under the lock of the card.</summary>
internal sealed class VulkanBackend : IComputeBackend
{
    /// <summary>What is left free at least for the results of the nodes, and for memory that is shared and not full.</summary>
    internal const long ScratchReserve = 128L << 20;

    // The products and sums of one submission. A longer one would delay a cancellation and what draws the screen.
    private const double MostWorkAtFirst = 20e9;
    private const double LeastWork = 0.5e9;

    // Attention with and without shared keys was measured on an RTX 2060 for heads of 64, 128 and 256 columns, up to 2,048 keys
    // and 455 rows. With this number the choice was at most a sixth slower than the better one.
    private const int UsualFullGroups = 56;
    private const string ScratchPurpose = "the results of the nodes";

    private readonly HashSet<VulkanWeight> _weights = [];
    private readonly HashSet<VulkanState> _states = [];
    private readonly HashSet<VulkanPlan> _plans = [];
    private VulkanBuffer? _scratch;
    private VulkanBuffer? _results;
    private bool _isDisposed;

    /// <param name="card">The card, which the backend disposes with itself.</param>
    /// <param name="usesHalves">Whether large products compute with 16 bits; null for what the card can do.</param>
    /// <param name="usesIntegers">
    /// Whether products with weights of 8 bits round the rows too, as the processor does; null for what the card can do.
    /// </param>
    /// <param name="groupMemory">The bytes that the invocations of a group may share; null for what the card gives.</param>
    /// <param name="fullGroups">What <see cref="FullGroups"/> is; null for the usual number.</param>
    /// <exception cref="ComputeDeviceException">The driver failed.</exception>
    internal VulkanBackend(
        VulkanDevice card,
        bool? usesHalves = null,
        bool? usesIntegers = null,
        uint? groupMemory = null,
        int? fullGroups = null
    )
    {
        Card = card;
        VulkanPhysicalDevice physical = card.Physical;
        UsesHalves = physical.HasFloat16 && (usesHalves ?? true);
        UsesIntegers = physical.HasIntegerDots && (usesIntegers ?? true);
        GroupMemory = groupMemory ?? physical.Limits.maxComputeSharedMemorySize;
        FullGroups = fullGroups ?? UsualFullGroups;
        Pipelines = new VulkanPipelines(card);
        Device = new ComputeDevice(
            physical.Name,
            "Vulkan",
            $"Vulkan {physical.ApiVersion}, {(UsesHalves ? "16-bit" : "32-bit")}{(UsesIntegers ? " and integer" : "")} products",
            FallbackReason: null
        );
    }

    public ComputeDevice Device { get; }

    public bool SelectsLargest => true;

    public int BatchFactor => 2;

    public bool RoundsByCapacity => true;

    internal VulkanDevice Card { get; }

    internal VulkanPipelines Pipelines { get; }

    internal bool UsesHalves { get; }

    internal bool UsesIntegers { get; }

    /// <summary>The bytes that the invocations of a group may share, at least <see cref="PlanCompiler.LeastGroupMemory"/>.</summary>
    internal uint GroupMemory { get; }

    /// <summary>The groups of attention with shared keys that keep the card busy while one of them reads the keys of a text.</summary>
    internal int FullGroups { get; }

    /// <summary>The products and sums that one submission of a new plan may have.</summary>
    internal double MostWork { get; private set; } = MostWorkAtFirst;

    /// <summary>The plan whose results the memory of the results holds.</summary>
    internal VulkanPlan? LastRun { get; set; }

    /// <summary>Opens the best card, or the one with the name. The failure of this result says why there is none.</summary>
    /// <param name="loader">The library of the system.</param>
    /// <param name="name"><see cref="ModelLoadOptions.GpuName"/>.</param>
    /// <param name="usesHalves">Whether large products may compute with 16 bits.</param>
    internal static OperationResult<VulkanBackend> Open(VulkanLoader loader, string? name, bool usesHalves = true)
    {
        OperationResult<VulkanDevice> opened = VulkanDevice.Open(loader, name);
        if (opened is not { Success: true, Data: { } card })
            return OperationResult.Fail<VulkanBackend>(opened.Message!);
        try
        {
            return OperationResult.Ok(new VulkanBackend(card, usesHalves));
        }
        catch (ComputeDeviceException e)
        {
            card.Dispose();
            return OperationResult.Fail<VulkanBackend>(e.Message);
        }
    }

    public string? WhyTooLarge(IReadOnlyList<WeightRequest> weights, IReadOnlyList<StateRequest> states) =>
        WhyTooLarge(new ModelMemory(weights, states));

    public string? WhyTooLarge(ModelMemory memory)
    {
        Int128 needed = 0;
        string? tooLong = null;
        foreach (WeightRequest weight in memory.Weights)
        {
            if (VulkanWeight.WhyUnsupported(weight) is { } reason)
                return reason;
            needed += VulkanWeight.BytesOf(weight);
            tooLong ??= Card.Physical.WhyTooLarge(
                VulkanRows.BytesOf(weight.Type, weight.Rows, weight.Columns),
                VulkanWeight.PurposeOf(weight)
            );
        }

        foreach (StateRequest state in memory.States)
        {
            Int128 bytes = VulkanRows.BytesOf(state.Type, state.Rows, state.Columns);
            needed += bytes;
            tooLong ??= Card.Physical.WhyTooLarge(bytes, PurposeOf(state));
        }

        long scratch = ScratchReserve;
        try
        {
            foreach (ComputeGraph graph in memory.Graphs)
                scratch = Math.Max(scratch, PlanCompiler.MeasureScratch(this, graph));
        }
        catch (NotSupportedException e)
        {
            return e.Message;
        }

        return Card.Memory.WhyTooLarge(needed + scratch) ?? tooLong ?? Card.Physical.WhyTooLarge(scratch, ScratchPurpose);
    }

    public IComputeWeight LoadWeight(WeightRequest request, IWeightSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        RequireSize(request.Name, request.Rows, request.Columns);
        lock (Card.Gate)
        {
            ObjectDisposedException.ThrowIf(_isDisposed, this);
            VulkanWeight weight = VulkanWeight.Load(Card.Memory, request, source);
            _weights.Add(weight);
            return weight;
        }
    }

    public IComputeState CreateState(StateRequest request)
    {
        RequireSize(request.Name, request.Rows, request.Columns);
        if (request.Type is not (TensorType.F32 or TensorType.F16))
            throw new ArgumentException($"The state '{request.Name}' is {request.Type}; a state is F32 or F16.");
        lock (Card.Gate)
        {
            ObjectDisposedException.ThrowIf(_isDisposed, this);
            VulkanRegion region = Card.Memory.Allocate(
                VulkanRows.BytesOf(request.Type, request.Rows, request.Columns),
                PurposeOf(request)
            );
            var state = new VulkanState(request, region, Card.Gate);
            _states.Add(state);
            Card.Memory.Clear(region);
            return state;
        }
    }

    public void CopyRows(IComputeState state, ReadOnlySpan<RowCopy> copies)
    {
        lock (Card.Gate)
        {
            ObjectDisposedException.ThrowIf(_isDisposed, this);
            VulkanState own = Own(state);
            int rows = own.Request.Rows;
            var parts = new List<(long, long, long)>(copies.Length);
            foreach (RowCopy copy in copies)
            {
                if (copy.Count < 0 || !IsInside(copy.Source, copy.Count, rows) || !IsInside(copy.Target, copy.Count, rows))
                    throw new ArgumentException($"{copy} is not inside the {rows} rows of the state '{own.Request.Name}'.");
                if (copy.Count > 0 && copy.Source != copy.Target)
                    parts.Add((copy.Source * own.RowBytes, copy.Target * own.RowBytes, copy.Count * own.RowBytes));
            }

            Card.Memory.Move(own.Rows.Region, [.. parts]);
        }
    }

    public IComputePlan Compile(
        ComputeGraph graph,
        IReadOnlyDictionary<string, IComputeWeight> weights,
        IReadOnlyDictionary<string, IComputeState> states
    )
    {
        graph.RequireBound(weights, states);
        lock (Card.Gate)
        {
            ObjectDisposedException.ThrowIf(_isDisposed, this);
            VulkanPlan plan = new PlanCompiler(this, graph, weights, states).Compile();
            _plans.Add(plan);
            return plan;
        }
    }

    public void Dispose()
    {
        lock (Card.Gate)
        {
            if (_isDisposed)
                return;
            _isDisposed = true;
            Card.Dispose(() =>
            {
                foreach (VulkanPlan plan in _plans)
                    plan.Free();
                foreach (VulkanWeight weight in _weights)
                    weight.Dispose();
                foreach (VulkanState state in _states)
                    state.Dispose();
                _scratch?.Free();
                _results?.Free();
                Pipelines.Free();
            });
        }
    }

    internal VulkanWeight Own(IComputeWeight weight)
    {
        if (weight is not VulkanWeight own || !_weights.Contains(own))
            throw new ArgumentException($"The weight '{weight.Request.Name}' was loaded by another backend.");
        ObjectDisposedException.ThrowIf(own.IsDisposed, own);
        return own;
    }

    internal VulkanState Own(IComputeState state)
    {
        if (state is not VulkanState own || !_states.Contains(own))
            throw new ArgumentException($"The state '{state.Request.Name}' was made by another backend.");
        ObjectDisposedException.ThrowIf(own.IsDisposed, own);
        return own;
    }

    /// <summary>
    /// The memory for what lives within one run, which all plans share. It grows when a larger plan runs for the first time, and
    /// is another object then.
    /// </summary>
    internal VulkanBuffer RequireScratch(long bytes) => Require(ref _scratch, bytes, VulkanMemoryKind.Card, ScratchPurpose);

    /// <summary>The memory where the host reads the outputs of the last run. It grows as the other does.</summary>
    internal VulkanBuffer RequireResults(long bytes) =>
        Require(ref _results, bytes, VulkanMemoryKind.Readback, "the outputs of a run");

    /// <summary>Makes the submissions of later plans shorter.</summary>
    internal void LimitWork(double mostWork) => MostWork = Math.Min(MostWork, Math.Max(mostWork, LeastWork));

    internal void Forget(VulkanPlan plan)
    {
        _plans.Remove(plan);
        if (LastRun == plan)
            LastRun = null;
    }

    // No run is under way, because each waits for its end.
    private VulkanBuffer Require(ref VulkanBuffer? buffer, long bytes, VulkanMemoryKind kind, string purpose)
    {
        if (buffer is null || buffer.Bytes < bytes)
        {
            buffer?.Free();
            buffer = null;
            buffer = new VulkanBuffer(Card, bytes, kind, purpose);
        }

        return buffer;
    }

    private static string PurposeOf(StateRequest request) => $"the state '{request.Name}'";

    private static void RequireSize(string name, int rows, int columns)
    {
        if (rows <= 0 || columns <= 0)
            throw new ArgumentException($"'{name}' has the size {rows} x {columns}.");
    }

    private static bool IsInside(int first, int count, int rows) => first >= 0 && first <= rows - count;
}
