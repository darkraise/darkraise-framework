using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Formats.Dfp;

namespace Darkraise.Imaging.Editor.Testing.Fakes;

public sealed class FakeSavePort : IDocumentSavePort
{
    public List<string> Saves { get; } = [];
    public List<IProgress<OperationProgress>?> Progress { get; } = [];

    /// <summary>One entry per call: the options the caller passed, or null for the member without them.</summary>
    public List<DfpSaveOptions?> Options { get; } = [];

    public SaveOutcome Result { get; set; } = SaveOutcome.Saved(1024);

    /// <summary>
    /// Full control over timing — a test proving the in-flight guard needs a save that has not finished
    /// yet. Takes priority over <see cref="Result"/>.
    /// </summary>
    public Func<string, CancellationToken, Task<SaveOutcome>>? Behavior { get; set; }

    public Task<SaveOutcome> SaveAsync(
        string path,
        IProgress<OperationProgress>? progress = null,
        CancellationToken ct = default
    ) => Record(path, null, progress, ct);

    public Task<SaveOutcome> SaveAsync(
        string path,
        DfpSaveOptions options,
        IProgress<OperationProgress>? progress,
        CancellationToken ct
    ) => Record(path, options, progress, ct);

    private Task<SaveOutcome> Record(
        string path,
        DfpSaveOptions? options,
        IProgress<OperationProgress>? progress,
        CancellationToken ct
    )
    {
        Saves.Add(path);
        Progress.Add(progress);
        Options.Add(options);
        return Behavior is { } behavior ? behavior(path, ct) : Task.FromResult(Result);
    }
}
