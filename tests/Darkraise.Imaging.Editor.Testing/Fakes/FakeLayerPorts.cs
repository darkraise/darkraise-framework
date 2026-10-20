using System.Collections.Immutable;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Ports;

namespace Darkraise.Imaging.Editor.Testing.Fakes;

public sealed class FakeLayerTreeSource : ILayerTreeSource
{
    public ImmutableArray<LayerRowInfo> Rows { get; private set; } = [];

    public event Action? Changed;

    /// <summary>Lets a test pin the teardown directly instead of inferring it from stale rows.</summary>
    public bool HasSubscribers => Changed is not null;

    public void Publish(ImmutableArray<LayerRowInfo> rows)
    {
        Rows = rows;
        Changed?.Invoke();
    }
}

/// <summary>
/// Engine command objects expose none of their constructor arguments, so this fake can only record a
/// command's type — which is exactly why every decision worth asserting lives in a planner and this
/// log pins orchestration: how many commands, in what order, and inside which history group.
/// </summary>
public sealed class FakeLayerEditPort : ILayerEditPort
{
    public List<string> Log { get; } = [];
    public List<DocumentCommand> Commands { get; } = [];
    public CommandResult Result { get; set; } = CommandResult.Ok();

    /// <summary>When set, <see cref="ExecuteAsync"/> fails with it instead of running the command, as a port whose
    /// engine faults does.</summary>
    public Exception? Throws { get; set; }

    public Task<CommandResult> ExecuteAsync(DocumentCommand command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (Throws is { } fault)
            return Task.FromException<CommandResult>(fault);
        Commands.Add(command);
        Log.Add($"cmd:{command.GetType().Name}");
        return Task.FromResult(Result);
    }

    public IDisposable BeginHistoryGroup(string displayName)
    {
        Log.Add($"group:{displayName}");
        return new Scope(this);
    }

    private sealed class Scope(FakeLayerEditPort owner) : IDisposable
    {
        public void Dispose() => owner.Log.Add("endgroup");
    }
}
