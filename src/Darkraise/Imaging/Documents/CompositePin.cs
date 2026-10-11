namespace Darkraise.Imaging.Documents;

/// <summary>
/// A revision pinned for compositing through a document's shared cache, carrying the cache stamp that was
/// read BEFORE the pin. That order is the point: a render that pinned a superseded revision then holds an
/// older stamp, so the cache refuses what it composites for every key the superseding edit dirtied.
/// </summary>
public readonly struct CompositePin : IDisposable
{
    internal CompositePin(DocumentRevision revision, int stamp)
    {
        Revision = revision;
        Stamp = stamp;
    }

    public DocumentRevision Revision { get; }

    public int Stamp { get; }

    public void Dispose() => Revision?.Release();
}
