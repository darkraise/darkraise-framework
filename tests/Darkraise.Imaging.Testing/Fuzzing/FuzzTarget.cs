namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>One fuzz target: what the campaign instruments, what its code hash covers, its budgets and its run.</summary>
/// <param name="Id">The target's id, such as <c>png-decode</c>.</param>
/// <param name="InstrumentPrefixes">The namespaces SharpFuzz instruments.</param>
/// <param name="SourcePaths">Repository-relative files and directories whose ids make the code hash.</param>
/// <param name="Budgets">The run's request and heap budgets.</param>
/// <param name="Dictionary">The libFuzzer dictionary's file name in the target's store, or null.</param>
/// <param name="SelfTest">A self-test target has no store, no ledger and is not replayed per push.</param>
/// <param name="Run">Runs one input; it decodes on the thread it is called on.</param>
/// <param name="Expected">
/// The exceptions a run may end with and still pass, or null for the codec rule: a <c>FileFormatException</c> that is
/// not a <c>CodecFaultException</c>.
/// </param>
public sealed record FuzzTarget(
    string Id,
    IReadOnlyList<string> InstrumentPrefixes,
    IReadOnlyList<string> SourcePaths,
    FuzzBudgets Budgets,
    string? Dictionary,
    bool SelfTest,
    Action<ReadOnlyMemory<byte>, FuzzContext> Run,
    Func<Exception, bool>? Expected = null
);

/// <param name="MaxRequest">The largest single CodecBuffers or DatabaseBuffers request.</param>
/// <param name="IdentifyBudget">The sum of requests before <see cref="FuzzContext.MarkIdentifyDone"/>.</param>
/// <param name="BufferBudget">The sum of every request in the run.</param>
/// <param name="HeapCeiling">GC-measured bytes allocated on the oracle's thread.</param>
public sealed record FuzzBudgets(long MaxRequest, long IdentifyBudget, long BufferBudget, long HeapCeiling);

/// <summary>What one run of a target can reach: its sink, its deadline token and the end of its identify phase.</summary>
public sealed class FuzzContext(CancellationToken cancellationToken)
{
    private volatile bool _identifyDone;

    /// <summary>Cancelled at the run's deadline.</summary>
    public CancellationToken CancellationToken { get; } = cancellationToken;

    /// <summary>The run's sink, or null until <see cref="UseSink"/>.</summary>
    public ContractSink? Sink { get; private set; }

    internal bool IdentifyDone => _identifyDone;

    /// <summary>Creates the run's one sink.</summary>
    /// <exception cref="InvalidOperationException">The run already created its sink.</exception>
    public ContractSink UseSink(bool chooseBgra)
    {
        if (Sink is not null)
            throw new InvalidOperationException("A run creates one sink.");
        Sink = new ContractSink(chooseBgra);
        return Sink;
    }

    /// <summary>Marks the end of the identify phase: later requests count toward the buffer budget only.</summary>
    public void MarkIdentifyDone() => _identifyDone = true;
}
