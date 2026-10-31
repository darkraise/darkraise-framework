namespace Darkraise.Imaging.Documents;

/// <summary>
/// Thrown by a document entry point that cannot answer with a <see cref="CommandResult"/> when the
/// document is read-only (<see cref="Document.ReadOnlyReason"/>). Thrown before any state is taken.
/// </summary>
public sealed class DocumentReadOnlyException(string reason) : InvalidOperationException(reason)
{
    public string Reason { get; } = reason;
}
