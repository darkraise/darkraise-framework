using Darkraise.Web.Networking;

namespace Darkraise.Web;

// localStorage and sessionStorage. Pages of the web share localStorage through the host's WebStorage, when it gives one. All else is
// the window's own and lasts as long, shared with its frames: sessionStorage, and both of them for each page file. The pages that
// share an area hear of each other's changes.
public sealed partial class WebPage
{
    // A page that changes items without end does not fill the memory of another one that is slow to hear of it.
    private const int MaxStorageEvents = 1000;
    private const long MaxStorageText = 16L * 1024 * 1024;

    private readonly WebStorage _ownStorage = new();

    // The changes on their way to the page, and the characters that they hold.
    private (int Count, long Text) _storagePosted;

    // Those of them that wait for their event, for tests with those on their way.
    internal (int Count, long Text) StorageHeld =>
        _current?.Scripting?.StorageQueued is var (count, text)
            ? (_storagePosted.Count + count, _storagePosted.Text + text)
            : _storagePosted;

    // Of the page shown, when it is one of the web that keeps items.
    private WebStorageKey? StorageKey =>
        _current is { Scripting: not null, Identity: { IsWeb: true, Origin.IsOpaque: false } } page ? SharedKey(page) : null;

    internal bool Uses(WebStorageKey key) => StorageKey is { } own && (own == key || SessionKey(own) == key);

    private static WebStorageKey SharedKey(Load load)
    {
        NetworkInitiator initiator = load.Identity.Initiator;
        return load.StorageKey ??= new WebStorageKey(WebSite.Of(initiator.TopLevel), initiator.Origin.ToString());
    }

    // No site has such a name, so that the window can hold both kinds.
    private static WebStorageKey SessionKey(WebStorageKey key) => key with { Site = "session " + key.Site };

    // Null for a page of the web without an origin of its own, such as one in a sandbox.
    private StorageArea? StorageOf(Load load, bool isSession)
    {
        if (load.Identity.IsWeb)
        {
            if (load.Identity.Origin.IsOpaque)
                return null;
            WebStorageKey key = SharedKey(load);
            return isSession ? Root._ownStorage.AreaOf(SessionKey(key)) : (_options.Storage ?? Root._ownStorage).AreaOf(key);
        }
        // Markup loaded without a file has areas for its own load.
        string kind = isSession ? "session" : "local";
        return load.Identity.FilePath is { } file
            ? _ownStorage.AreaOf(new WebStorageKey(kind + " " + file, ""))
            : (load.Storage ??= new WebStorage()).AreaOf(new WebStorageKey(kind, ""));
    }

    // An item of a storage changed: the page hears of it in a turn of its own, unless it did it itself.
    internal void HearStorage(WebStorageKey key, WebStorageChange change, object? source)
    {
        if (!Uses(key) || _current!.Scripting is not { } scripting || ReferenceEquals(scripting, source))
            return;
        if (!scripting.Dom.IsRunnable || !scripting.Dom.HearsStorage)
            return;
        long length = (long)(change.Key?.Length ?? 0) + (change.OldValue?.Length ?? 0) + (change.NewValue?.Length ?? 0);
        string address = (source as PageScripting)?.Identity is { } identity ? identity.Address + identity.Hash : "";
        length += address.Length;
        if (StorageHeld is var (count, text) && (count >= MaxStorageEvents || text + length > MaxStorageText))
            return;
        bool isSession = StorageKey != key;
        _storagePosted = (_storagePosted.Count + 1, _storagePosted.Text + length);
        _host.Post(() =>
        {
            _storagePosted = (_storagePosted.Count - 1, _storagePosted.Text - length);
            if (!_disposed && _current?.Scripting == scripting && scripting.Dom.IsRunnable)
                scripting.QueueStorageEvent(change, length, address, isSession);
        });
    }

    private sealed partial class PageScripting
    {
        /// <summary>Gets the changes whose events have not been dispatched yet; they go with the page.</summary>
        public (int Count, long Text) StorageQueued { get; private set; }

        public void QueueStorageEvent(WebStorageChange change, long length, string address, bool isSession)
        {
            StorageQueued = (StorageQueued.Count + 1, StorageQueued.Text + length);
            Dom.QueueStorageEvent(
                change,
                address,
                isSession,
                () => StorageQueued = (StorageQueued.Count - 1, StorageQueued.Text - length)
            );
        }
    }
}
