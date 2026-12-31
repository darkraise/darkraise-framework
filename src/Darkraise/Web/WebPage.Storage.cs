using Darkraise.Web.Networking;

namespace Darkraise.Web;

// localStorage and sessionStorage. Pages of the web share localStorage through the host's WebStorage, when it gives one, and hear
// of each other's changes. All else is this WebPage's own and lasts as long: sessionStorage, and both of them for each page file.
public sealed partial class WebPage
{
    // A page that changes items without end does not fill the memory of another one that is slow to hear of it.
    private const int MaxStorageEvents = 1000;

    private readonly WebStorage _ownStorage = new();
    private int _storageEvents;

    // Of the page shown, when it has a part of the shared storage.
    internal WebStorageKey? StorageKey =>
        _current is { Scripting: not null, Identity: { IsWeb: true, Origin.IsOpaque: false } } page ? SharedKey(page) : null;

    private static WebStorageKey SharedKey(Load load)
    {
        NetworkInitiator initiator = load.Identity.Initiator;
        return load.StorageKey ??= new WebStorageKey(WebSite.Of(initiator.TopLevel), initiator.Origin.ToString());
    }

    private StorageArea StorageOf(Load load, bool isSession)
    {
        bool isWeb = load.Identity is { IsWeb: true, Origin.IsOpaque: false };
        if (isWeb && !isSession && _options.Storage is { } shared)
            return shared.AreaOf(SharedKey(load));
        // Markup loaded without a file has areas for its own load.
        string kind = isSession ? "session" : "local";
        if (!isWeb && load.Identity.FilePath is null)
            return (load.Storage ??= new WebStorage()).AreaOf(new WebStorageKey(kind, ""));
        string name = isWeb ? SharedKey(load).ToString() : load.Identity.FilePath!;
        return _ownStorage.AreaOf(new WebStorageKey(kind, name));
    }

    // An item of the shared storage changed: the page hears of it in a turn of its own, unless it did it itself.
    internal void HearStorage(WebStorageKey key, WebStorageChange change, object? source)
    {
        if (StorageKey != key || _current!.Scripting is not { } scripting || ReferenceEquals(scripting, source))
            return;
        if (!scripting.Dom.HearsStorage || _storageEvents >= MaxStorageEvents)
            return;
        string address = (source as PageScripting)?.Identity is { } identity ? identity.Address + identity.Hash : "";
        _storageEvents++;
        _host.Post(() =>
        {
            _storageEvents--;
            if (!_disposed && _current?.Scripting == scripting)
                scripting.Dom.QueueStorageEvent(change, address);
        });
    }
}
