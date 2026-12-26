namespace Darkraise.IO.Containers;

// The cancellation checks of the container table loops, each named so a test can see where it fired and cancel there.
// The position is the entry's index; the hook runs before the token is checked, so a hook that cancels stops the read
// at that same check.
internal static class ContainerCheckpoints
{
    internal const string HeifIloc = "heif.iloc";
    internal const string HeifIpma = "heif.ipma";

    // One check per extent of an item's data.
    internal const string HeifItemExtent = "heif.item-extent";

    internal const string IsoStts = "iso.stts";
    internal const string IsoStsc = "iso.stsc";
    internal const string IsoCtts = "iso.ctts";

    // A table loop checks at entry 0 and every this many entries after it.
    internal const int Stride = 4096;

    [ThreadStatic]
    internal static Action<string, long>? Hook;

    internal static void Check(string id, long position, CancellationToken cancellationToken)
    {
        Hook?.Invoke(id, position);
        cancellationToken.ThrowIfCancellationRequested();
    }

    internal static void CheckEntry(string id, long index, CancellationToken cancellationToken)
    {
        if (index % Stride == 0)
        {
            Check(id, index, cancellationToken);
        }
    }
}
