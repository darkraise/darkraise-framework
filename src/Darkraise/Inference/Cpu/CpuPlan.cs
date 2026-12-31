using System.Buffers;
using Darkraise.Inference.Compute;

namespace Darkraise.Inference.Cpu;

/// <summary>Where the rows of a value lie.</summary>
/// <param name="Value">The value.</param>
/// <param name="Start">The address of the first row, or its distance from the start of the scratch memory in bytes.</param>
/// <param name="IsScratch">Whether <paramref name="Start"/> is such a distance.</param>
/// <param name="Stride">The columns from one row to the next, which are more than the value has when it is a slice.</param>
internal readonly record struct ValuePlace(GraphValue Value, nint Start, bool IsScratch, int Stride);

/// <summary>What a plan keeps alive while it exists.</summary>
/// <param name="Inputs">The memory of the inputs, which is the plan's own; null for none.</param>
/// <param name="Shared">Memory of weights and states, with a reference taken for each.</param>
/// <param name="Constants">The tables given with the graph, pinned.</param>
internal sealed record PlanMemory(NativeBlock? Inputs, IReadOnlyList<NativeBlock> Shared, IReadOnlyList<MemoryHandle> Constants)
{
    internal void Release()
    {
        Inputs?.Dispose();
        foreach (NativeBlock block in Shared)
            block.DangerousRelease();
        foreach (MemoryHandle constant in Constants)
            constant.Dispose();
    }
}

/// <summary>The steps of a graph with every address resolved but that of the scratch memory.</summary>
internal sealed unsafe class CpuPlan : IComputePlan
{
    private readonly CpuBackend _backend;
    private readonly ComputeGraph _graph;
    private readonly CpuStep[] _steps;
    private readonly ValuePlace[] _places;
    private readonly PlanMemory _memory;
    private readonly long _scratchBytes;
    private readonly int[] _counts;
    private byte* _scratch;
    private bool _isDisposed;

    /// <param name="backend">What runs the plan.</param>
    /// <param name="graph">The graph.</param>
    /// <param name="steps">What its nodes became.</param>
    /// <param name="places">The place of each value, in the order of the graph.</param>
    /// <param name="memory">What the places point into.</param>
    /// <param name="scratchBytes">The scratch memory that a run needs.</param>
    /// <param name="threads">The most threads that work on a step.</param>
    internal CpuPlan(
        CpuBackend backend,
        ComputeGraph graph,
        CpuStep[] steps,
        ValuePlace[] places,
        PlanMemory memory,
        long scratchBytes,
        int threads
    )
    {
        _backend = backend;
        _graph = graph;
        _steps = steps;
        _places = places;
        _memory = memory;
        _scratchBytes = scratchBytes;
        _counts = new int[graph.Axes.Count];
        Threads = threads;
    }

    internal int Threads { get; }

    internal long ScratchBytes => _scratchBytes;

    internal WorkerTeam Team => _backend.Team;

    internal CpuKernels Kernels => _backend.Kernels;

    public Span<int> Integers(GraphValue input) => new((void*)Input(input, TensorType.I32), input.Rows * input.Columns);

    public Span<float> Floats(GraphValue input) => new((void*)Input(input, TensorType.F32), input.Rows * input.Columns);

    public void Run(ReadOnlySpan<AxisCount> rows, CancellationToken cancellationToken)
    {
        lock (_backend.Gate)
        {
            ObjectDisposedException.ThrowIf(_isDisposed, this);
            _backend.LastRun = null;
            _graph.CountRows(rows, _counts);
            _graph.CheckIndexes(this, _counts);
            _scratch = _backend.RequireScratch(_scratchBytes);
            foreach (CpuStep step in _steps)
            {
                cancellationToken.ThrowIfCancellationRequested();
                step.Run(this);
            }

            _backend.LastRun = this;
        }
    }

    public ReadOnlySpan<float> Read(GraphValue output)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        if (!_graph.Outputs.Contains(output))
            throw new ArgumentException($"{output} is not an output of this graph.", nameof(output));
        if (_backend.LastRun != this)
            throw new InvalidOperationException("The results are gone: this plan was not the last one to run to its end.");
        return new ReadOnlySpan<float>(At(_places[output.Index]), Count(output) * output.Columns);
    }

    public void Dispose()
    {
        lock (_backend.Gate)
        {
            _backend.Forget(this);
            Release();
        }
    }

    /// <summary>Frees the plan's memory; the caller holds the lock of the backend.</summary>
    internal void Release()
    {
        if (_isDisposed)
            return;
        _isDisposed = true;
        _memory.Release();
    }

    /// <summary>The first row of a value in this run.</summary>
    internal void* At(in ValuePlace place) => place.IsScratch ? _scratch + place.Start : (void*)place.Start;

    /// <summary>The rows of a value in this run.</summary>
    internal int Count(GraphValue value) => value.RowsIn(_counts);

    private nint Input(GraphValue input, TensorType type)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        return
            input.Kind == GraphValueKind.Input
            && input.Type == type
            && input.Index < _places.Length
            && _places[input.Index].Value == input
            ? _places[input.Index].Start
            : throw new ArgumentException($"{input} is not an input of {type} of this graph.", nameof(input));
    }
}
