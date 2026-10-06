using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Documents;

namespace Darkraise.Imaging.Editor.Testing.Fakes;

public sealed class FakeSavePort : IDocumentSavePort
{
    public List<string> Saves { get; } = [];
    public List<IProgress<OperationProgress>?> Progress { get; } = [];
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
    )
    {
        Saves.Add(path);
        Progress.Add(progress);
        return Behavior is { } behavior ? behavior(path, ct) : Task.FromResult(Result);
    }
}
