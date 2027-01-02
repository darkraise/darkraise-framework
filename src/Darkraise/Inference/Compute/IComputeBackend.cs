namespace Darkraise.Inference.Compute;

/// <summary>A tensor of the model that is to be loaded.</summary>
/// <param name="Name">The canonical name, which graphs use too.</param>
/// <param name="Type">The type that <see cref="IWeightSource"/> gives.</param>
/// <param name="Rows">The rows; an output's width for the weight of a product.</param>
/// <param name="Columns">The columns; an input's width for the weight of a product.</param>
internal readonly record struct WeightRequest(string Name, TensorType Type, int Rows, int Columns)
{
    /// <summary>The bytes of the rows, with their scales.</summary>
    internal long Bytes => Rows * (Type.RowBytes(Columns) + (Type == TensorType.I8Row ? sizeof(float) : 0));
}

/// <summary>Rows that live between runs. They are zeros at first.</summary>
/// <param name="Name">The name that graphs use.</param>
/// <param name="Type">F16 or F32.</param>
/// <param name="Rows">The rows.</param>
/// <param name="Columns">The columns.</param>
internal readonly record struct StateRequest(string Name, TensorType Type, int Rows, int Columns)
{
    internal long Bytes => Rows * Type.RowBytes(Columns);
}

/// <summary>Neighbouring rows that move inside a state. The two places may overlap.</summary>
/// <param name="Source">The first row to read.</param>
/// <param name="Target">The first row to write.</param>
/// <param name="Count">The rows.</param>
internal readonly record struct RowCopy(int Source, int Target, int Count);

/// <summary>The rows that an axis has in one run.</summary>
/// <param name="Axis">The axis.</param>
/// <param name="Count">Its rows, at most its capacity.</param>
internal readonly record struct AxisCount(GraphAxis Axis, int Count);

/// <summary>The numbers of one weight. Several threads may read at the same time.</summary>
internal interface IWeightSource
{
    /// <summary>Copies whole rows, in the little-endian form of a file.</summary>
    /// <param name="firstRow">The first row.</param>
    /// <param name="rows">Where they go; its length says how many there are.</param>
    void ReadRows(int firstRow, Span<byte> rows);

    /// <summary>Copies the scales of rows of <see cref="TensorType.I8Row"/>. No other type has any.</summary>
    /// <param name="firstRow">The first row.</param>
    /// <param name="scales">One for each row.</param>
    void ReadScales(int firstRow, Span<float> scales);
}

/// <summary>A weight in the form that its backend works with. The backend frees what is left when it is disposed.</summary>
internal interface IComputeWeight : IDisposable
{
    WeightRequest Request { get; }
}

/// <summary>A state of a backend, which frees what is left when it is disposed.</summary>
internal interface IComputeState : IDisposable
{
    StateRequest Request { get; }
}

/// <summary>What does the arithmetic. It runs one plan at a time and locks for it.</summary>
internal interface IComputeBackend : IDisposable
{
    ComputeDevice Device { get; }

    /// <summary>Whether it knows <see cref="Compute.SelectLargest"/>, because the host would read whole rows too slowly.</summary>
    bool SelectsLargest => false;

    /// <summary>
    /// How many times as much as the processor a translator gives the backend to do at once. A graphics card is only fast with
    /// many rows, and larger ones cost more memory.
    /// </summary>
    int BatchFactor => 1;

    /// <summary>
    /// Whether the rounding of a product depends on the rows that its plan was compiled for. Then plans for different numbers of
    /// them give a text other bits.
    /// </summary>
    bool RoundsByCapacity => false;

    /// <summary>
    /// Null when the backend can hold the weights and states, else the reason, with both numbers when the memory is too small.
    /// </summary>
    string? WhyTooLarge(IReadOnlyList<WeightRequest> weights, IReadOnlyList<StateRequest> states);

    /// <summary>The same for a whole model. A backend with little memory counts the results of its graphs too.</summary>
    string? WhyTooLarge(ModelMemory memory) => WhyTooLarge(memory.Weights, memory.States);

    IComputeWeight LoadWeight(WeightRequest request, IWeightSource source);

    IComputeState CreateState(StateRequest request);

    void CopyRows(IComputeState state, ReadOnlySpan<RowCopy> copies);

    /// <exception cref="ArgumentException">
    /// A weight or a state of the graph is missing or has another size (<see cref="ComputeGraph.RequireBound"/>).
    /// </exception>
    /// <exception cref="NotSupportedException">The backend does not know a node of the graph, or not with this type.</exception>
    IComputePlan Compile(
        ComputeGraph graph,
        IReadOnlyDictionary<string, IComputeWeight> weights,
        IReadOnlyDictionary<string, IComputeState> states
    );

    /// <summary>
    /// Runs work of the host in chunks, such as the choice of the next tokens, on the threads that the backend has while no plan
    /// runs. Without any the caller does it alone. The first exception is thrown here again. The work uses nothing of the
    /// backend, which is busy with it.
    /// </summary>
    void RunOnHost(int chunks, Action<int> body)
    {
        for (int i = 0; i < chunks; i++)
            body(i);
    }
}

/// <summary>A graph that is ready to run on its backend.</summary>
internal interface IComputePlan : IDisposable
{
    /// <summary>The place of an I32 input, with room for the capacity of its axis. It keeps its numbers between runs.</summary>
    Span<int> Integers(GraphValue input);

    /// <summary>The place of an F32 input, with room for the capacity of its axis. It keeps its numbers between runs.</summary>
    Span<float> Floats(GraphValue input);

    /// <param name="rows">The rows of every axis of the graph, each once.</param>
    /// <param name="cancellationToken">Ends the run between two steps. The states then hold what was stored so far.</param>
    /// <exception cref="ArgumentException">
    /// A count or an index is out of range (<see cref="ComputeGraph.CountRows"/>, <see cref="ComputeGraph.CheckIndexes"/>).
    /// </exception>
    /// <exception cref="NotFiniteNumberException">
    /// A product was given a value that is not finite, which 8-bit numbers would hide, or gave one. The backend stays usable.
    /// </exception>
    /// <exception cref="ComputeDeviceException">The device was lost or ran out of memory; the backend cannot be used again.</exception>
    void Run(ReadOnlySpan<AxisCount> rows, CancellationToken cancellationToken);

    /// <summary>The rows of an output of the last run; valid until the next one. The host may change them.</summary>
    Span<float> Read(GraphValue output);
}
