using System.Runtime.InteropServices;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Vulkan.Device;
using Darkraise.Inference.Vulkan.Native;

namespace Darkraise.Inference.Vulkan.Plans;

/// <summary>The bytes that a plan needs of each kind of memory that is not fixed.</summary>
internal readonly record struct PlanSizes(long Scratch, long Parameters, long Results);

/// <summary>
/// The commands of a graph, recorded once for the capacity of its axes. A run writes the inputs, the rows of each axis and the
/// groups of each call into memory that the commands read, and hands them to the card again.
/// </summary>
internal sealed unsafe class VulkanPlan : IComputePlan
{
    // One runs while the next one is ready, so that the card never waits for the host.
    private const int MostAhead = 2;
    private const double LongestMilliseconds = 100;

    private readonly VulkanBackend _backend;
    private readonly VulkanDevice _card;
    private readonly ComputeGraph _graph;
    private readonly Dispatch[][] _submissions;
    private readonly Place[] _places;
    private readonly Dictionary<GraphValue, long> _results;
    private readonly IReadOnlyList<SharedRegion> _kept;
    private readonly IReadOnlyList<RotationTable> _rotations;
    private readonly PlanSizes _sizes;
    private readonly GraphValue[] _given;
    private readonly Array?[] _inputs;
    private readonly int[] _counts;
    private readonly Dictionary<KeySharing, bool> _areShared = [];
    private readonly nint[] _commands;
    private readonly ulong[] _tickets;
    private readonly VulkanBuffer _parameters;
    private readonly ulong _clock;
    private readonly ulong[] _times;
    private readonly double _mostWork;
    private VulkanBuffer? _scratch;
    private VulkanBuffer? _output;
    private bool _isDisposed;

    /// <param name="backend">What runs the plan.</param>
    /// <param name="graph">The graph.</param>
    /// <param name="submissions">The calls, in the parts that are handed to the card one by one.</param>
    /// <param name="places">The place of each value, in the order of the graph.</param>
    /// <param name="results">Where each output starts in the memory of the results.</param>
    /// <param name="kept">Memory that the plan needs, with a reference taken for each.</param>
    /// <param name="rotations">What the host computes of the positions for each run.</param>
    /// <param name="sizes">The memory that a run needs.</param>
    internal VulkanPlan(
        VulkanBackend backend,
        ComputeGraph graph,
        Dispatch[][] submissions,
        Place[] places,
        Dictionary<GraphValue, long> results,
        IReadOnlyList<SharedRegion> kept,
        IReadOnlyList<RotationTable> rotations,
        PlanSizes sizes
    )
    {
        _backend = backend;
        _card = backend.Card;
        _graph = graph;
        _submissions = submissions;
        _places = places;
        _results = results;
        _kept = kept;
        _rotations = rotations;
        _sizes = sizes;
        _counts = new int[graph.Axes.Count];
        _given = [.. graph.Values.Where(value => value.Kind == GraphValueKind.Input)];
        _inputs = new Array?[graph.Values.Count];
        foreach (GraphValue input in _given)
            _inputs[input.Index] =
                input.Type == TensorType.I32 ? new int[input.Rows * input.Columns] : new float[input.Rows * input.Columns];
        _commands = new nint[submissions.Length];
        _tickets = new ulong[submissions.Length];
        _times = new ulong[submissions.Length * 2];
        _mostWork = backend.MostWork;
        long groups = submissions.Sum(calls => (long)calls.Length) * sizeof(VkDispatchIndirectCommand);
        _parameters = new VulkanBuffer(_card, sizes.Parameters + groups, VulkanMemoryKind.Upload, "the inputs of a run");
        try
        {
            for (int i = 0; i < _commands.Length; i++)
                _commands[i] = _card.CreateCommands();
            if (_card.Physical.TimestampMask != 0)
                _clock = CreateClock((uint)_times.Length);
        }
        catch
        {
            FreeOwn();
            throw;
        }
    }

    /// <summary>The parts that are handed to the card one by one.</summary>
    internal int Submissions => _submissions.Length;

    internal long ScratchBytes => _sizes.Scratch;

    /// <summary>How long the longest of them took in the last run; 0 on a card without a clock.</summary>
    internal double LastMilliseconds { get; private set; }

    /// <summary>How often the commands were recorded.</summary>
    internal int Recordings { get; private set; }

    /// <summary>The groups that the last run had of a shader.</summary>
    internal long GroupsOf(string module)
    {
        var groups = (VkDispatchIndirectCommand*)(_parameters.Start + _sizes.Parameters);
        return _submissions.SelectMany(calls => calls).Index().Where(call => call.Item.Shader.Module == module).Sum(Count);

        long Count((int Place, Dispatch Call) call) => (long)groups[call.Place].x * groups[call.Place].y;
    }

    public Span<int> Integers(GraphValue input) => (int[])Input(input, TensorType.I32);

    public Span<float> Floats(GraphValue input) => (float[])Input(input, TensorType.F32);

    public void Run(ReadOnlySpan<AxisCount> rows, CancellationToken cancellationToken)
    {
        lock (_card.Gate)
        {
            ObjectDisposedException.ThrowIf(_isDisposed, this);
            _backend.LastRun = null;
            _card.RequireUsable();
            _graph.CountRows(rows, _counts);
            _graph.CheckIndexes(this, _counts);
            VulkanBuffer scratch = _backend.RequireScratch(_sizes.Scratch),
                output = _backend.RequireResults(_sizes.Results);
            if (scratch != _scratch || output != _output)
                Record(scratch, output);
            WriteParameters();
            Submit(cancellationToken);

            uint given = ((uint*)output.Start)[0],
                gave = ((uint*)output.Start)[1],
                failed = Math.Min(given, gave);
            if (failed != uint.MaxValue)
                throw new NotFiniteNumberException(
                    $"Product '{_graph.Nodes[(int)failed].Name}' {(given <= gave ? "was given" : "gave")} a value that is not finite."
                );
            _backend.LastRun = this;
        }
    }

    public Span<float> Read(GraphValue output)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        if (!_results.TryGetValue(output, out long start))
            throw new ArgumentException($"{output} is not an output of this graph.", nameof(output));
        if (_backend.LastRun != this)
            throw new InvalidOperationException("The results are gone: this plan was not the last one to run to its end.");
        return new Span<float>(_output!.Start + start, output.RowsIn(_counts) * output.Columns);
    }

    public void Dispose()
    {
        lock (_card.Gate)
        {
            if (_isDisposed)
                return;
            _isDisposed = true;
            // What a hanging card may still use is freed with the backend.
            if (!_card.TryFinish())
                return;
            _backend.Forget(this);
            Free();
        }
    }

    /// <summary>Frees everything of the plan. The caller holds the lock of the card, and nothing runs on it any more.</summary>
    internal void Free()
    {
        _isDisposed = true;
        FreeOwn();
        foreach (SharedRegion region in _kept)
            region.Release();
    }

    private void FreeOwn()
    {
        foreach (nint commands in _commands)
        {
            if (commands != 0)
                _card.FreeCommands(commands);
        }

        if (_clock != 0)
            _card.Functions.vkDestroyQueryPool(_card.Handle, _clock, null);
        _parameters.Free();
    }

    private void Submit(CancellationToken cancellationToken)
    {
        int submitted = 0;
        try
        {
            for (; submitted < _commands.Length; submitted++)
            {
                if (submitted >= MostAhead)
                    _card.Wait(_tickets[submitted - MostAhead]);
                cancellationToken.ThrowIfCancellationRequested();
                _tickets[submitted] = _card.Submit(_commands[submitted]);
            }
        }
        finally
        {
            // The next run writes over what these read.
            if (submitted > 0 && !_card.IsLost)
                _card.Wait(_tickets[submitted - 1]);
        }

        ReadClock();
    }

    private void Record(VulkanBuffer scratch, VulkanBuffer output)
    {
        _scratch = _output = null;
        VulkanDeviceFunctions functions = _card.Functions;
        ulong place = (ulong)_sizes.Parameters;
        byte* push = stackalloc byte[PushConstants.MaxBytes];
        for (int i = 0; i < _submissions.Length; i++)
        {
            nint commands = _commands[i];
            _card.Begin(commands);
            if (_clock != 0)
            {
                functions.vkCmdResetQueryPool(commands, _clock, (uint)i * 2, 2);
                functions.vkCmdWriteTimestamp2(commands, VkPipelineStageFlags2.AllCommands, _clock, (uint)i * 2);
            }

            if (i == 0)
            {
                _card.Barrier(commands);
                functions.vkCmdFillBuffer(commands, scratch.Handle, 0, PlanCompiler.StatusBytes, uint.MaxValue);
                _card.Barrier(commands);
            }

            ulong bound = 0;
            foreach (Dispatch call in _submissions[i])
            {
                if (call.WaitsForEarlier)
                    _card.ShaderBarrier(commands);
                if (_backend.Pipelines[call.Shader] is var pipeline && pipeline != bound)
                    functions.vkCmdBindPipeline(commands, VkPipelineBindPoint.Compute, bound = pipeline);
                call.Push.Write(new Span<byte>(push, PushConstants.MaxBytes), kind =>
                    kind switch
                    {
                        PlaceKind.Scratch => scratch.Address,
                        PlaceKind.Results => output.Address,
                        _ => _parameters.Address,
                    }
                );
                functions.vkCmdPushConstants(
                    commands,
                    _backend.Pipelines.Layout,
                    VkShaderStageFlags.Compute,
                    0,
                    PushConstants.MaxBytes,
                    push
                );
                functions.vkCmdDispatchIndirect(commands, _parameters.Handle, place);
                place += (ulong)sizeof(VkDispatchIndirectCommand);
            }

            if (i == _submissions.Length - 1)
            {
                _card.Barrier(commands);
                VkBufferCopy status = new() { size = PlanCompiler.StatusBytes };
                functions.vkCmdCopyBuffer(commands, scratch.Handle, output.Handle, 1, &status);
                _card.Barrier(commands);
            }

            if (_clock != 0)
                functions.vkCmdWriteTimestamp2(commands, VkPipelineStageFlags2.AllCommands, _clock, (uint)i * 2 + 1);
            _card.End(commands);
        }

        (_scratch, _output) = (scratch, output);
        Recordings++;
    }

    private void WriteParameters()
    {
        byte* start = _parameters.Start;
        _counts.CopyTo(new Span<int>(start, _counts.Length));
        foreach (GraphValue input in _given)
        {
            Array numbers = _inputs[input.Index]!;
            ReadOnlySpan<byte> bytes = numbers is int[] integers
                ? MemoryMarshal.AsBytes<int>(integers)
                : MemoryMarshal.AsBytes<float>((float[])numbers);
            Place place = _places[input.Index];
            int row = input.Columns * VulkanRows.WordBytes,
                step = (int)place.Words * VulkanRows.WordBytes,
                count = input.RowsIn(_counts);
            var target = new Span<byte>(start + place.Start, step * input.Rows);
            if (row == step)
                bytes[..(row * count)].CopyTo(target);
            else
                for (int i = 0; i < count; i++)
                    bytes.Slice(i * row, row).CopyTo(target[(i * step)..]);
        }

        foreach (RotationTable table in _rotations)
        {
            GraphValue positions = table.Positions;
            table.Write(
                ((int[])_inputs[positions.Index]!).AsSpan(0, positions.RowsIn(_counts)),
                new Span<byte>(start + table.Place.Start, (int)table.Place.Words * VulkanRows.WordBytes * positions.Rows)
            );
        }

        _areShared.Clear();
        var groups = (VkDispatchIndirectCommand*)(start + _sizes.Parameters);
        foreach (Dispatch[] calls in _submissions)
        foreach (Dispatch call in calls)
            *groups++ = new()
            {
                x = call.GroupsPerRow,
                y = IsMade(call) ? call.GroupsFor(_counts) : 0,
                z = 1,
            };
    }

    private bool IsMade(Dispatch call)
    {
        if (call.Choice is not { } choice)
            return true;
        if (!_areShared.TryGetValue(choice.Sharing, out bool isShared))
        {
            GraphValue starts = choice.Sharing.Starts;
            int numbers = starts.RowsIn(_counts) * starts.Columns;
            isShared = choice.Sharing.IsFaster(((int[])_inputs[starts.Index]!).AsSpan(0, numbers), _backend.FullGroups);
            _areShared.Add(choice.Sharing, isShared);
        }

        return choice.AreShared == isShared;
    }

    private ulong CreateClock(uint times)
    {
        VkQueryPoolCreateInfo create = new() { queryType = VkQueryType.Timestamp, queryCount = times };
        ulong clock;
        _card.Check(_card.Functions.vkCreateQueryPool(_card.Handle, &create, null, &clock), "vkCreateQueryPool");
        return clock;
    }

    private void ReadClock()
    {
        if (_clock == 0)
            return;
        fixed (ulong* start = _times)
            _card.Check(
                _card.Functions.vkGetQueryPoolResults(
                    _card.Handle,
                    _clock,
                    0,
                    (uint)_times.Length,
                    (nuint)_times.Length * sizeof(ulong),
                    start,
                    sizeof(ulong),
                    VkQueryResultFlags.Bits64 | VkQueryResultFlags.Wait
                ),
                "vkGetQueryPoolResults"
            );
        double longest = 0;
        for (int i = 0; i < _times.Length; i += 2)
            longest = Math.Max(longest, (_times[i + 1] - _times[i]) & _card.Physical.TimestampMask);
        LastMilliseconds = longest * _card.Physical.Limits.timestampPeriod / 1e6;
        if (LastMilliseconds > LongestMilliseconds)
            _backend.LimitWork(_mostWork / 2);
    }

    private Array Input(GraphValue input, TensorType type)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        return
            input.Kind == GraphValueKind.Input
            && input.Type == type
            && input.Index < _graph.Values.Count
            && _graph.Values[input.Index] == input
            ? _inputs[input.Index]!
            : throw new ArgumentException($"{input} is not an input of {type} of this graph.", nameof(input));
    }
}
