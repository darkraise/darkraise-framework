using Darkraise.Web.Networking;

namespace Darkraise.Web;

// localStorage and sessionStorage. Pages of the web share localStorage through the host's WebStorage, when it gives one. All else is
// the window's own and lasts as long, shared with its frames: sessionStorage, and both of them for each page file. The pages that
// share an area hear of each other's changes.
public sealed partial class WebPage
{
    // A page that changes items without end does not fill the memory of another one that is slow to hear of it.
    private const int MaxStorageEvents = 1000;

    private readonly WebStorage _ownStorage = new();
    private int _storageEvents;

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
        if (!scripting.Dom.HearsStorage || _storageEvents >= MaxStorageEvents)
            return;
        bool isSession = StorageKey != key;
        string address = (source as PageScripting)?.Identity is { } identity ? identity.Address + identity.Hash : "";
        _storageEvents++;
        _host.Post(() =>
        {
            _storageEvents--;
            if (!_disposed && _current?.Scripting == scripting)
                scripting.Dom.QueueStorageEvent(change, address, isSession);
        });
    }
}
