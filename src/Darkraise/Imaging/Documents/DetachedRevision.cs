namespace Darkraise.Imaging.Documents;

/// <summary>
/// A revision built for reading and never published (<see cref="Document.RenderDevelopedAsync"/>). It holds the only
/// reference to that revision, so its pixels stay valid until <see cref="Dispose"/> releases them.
/// </summary>
public sealed class DetachedRevision : IDisposable
{
    private int _disposed;

    internal DetachedRevision(DocumentRevision revision) => Revision = revision;

    public DocumentRevision Revision { get; }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
            Revision.Release();
    }
}
