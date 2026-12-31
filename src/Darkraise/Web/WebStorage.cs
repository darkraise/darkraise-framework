namespace Darkraise.Web;

/// <summary>
/// What web pages keep with <c>localStorage</c>, for all pages that are given the same one (<see cref="WebPageOptions.Storage"/>): an
/// area for each site and origin of at most 5 Mi characters, 20 MiB for each site and 50 MiB in all. Where room is needed, the site
/// that has the most gives it, its area unused for longest first, so that no site pushes out what others keep. The pages of an
/// origin are told of each other's changes by the <c>storage</c> event. It belongs to the thread of its pages.
/// </summary>
public sealed class WebStorage
{
    /// <summary>The most that one area holds: 5 Mi characters of keys and values, which take 10 MiB in UTF-16.</summary>
    public const long MaxAreaBytes = 10 * 1024 * 1024;

    /// <summary>The most that the areas of one site hold together, those of the frames on its pages included: 20 MiB.</summary>
    public const long MaxSiteBytes = 20 * 1024 * 1024;

    /// <summary>The most that all areas hold together: 50 MiB.</summary>
    public const long MaxBytes = 50 * 1024 * 1024;

    // Those without items count too.
    internal const int MaxAreas = 1024;

    private readonly IWebStorageKeeper? _keeper;
    private readonly Dictionary<WebStorageKey, StorageArea> _areas = [];
    private readonly List<WebPage> _pages = [];
    private long _bytes;
    private long _uses;

    /// <summary>Creates a storage.</summary>
    /// <param name="keeper">What reads and keeps the items beyond this object; null keeps them in memory alone.</param>
    public WebStorage(IWebStorageKeeper? keeper = null) => _keeper = keeper;

    /// <summary>
    /// Removes the items of all pages from the memory, also those of the pages that are shown; the keeper is not told and has to
    /// forget them by itself.
    /// </summary>
    public void Clear()
    {
        foreach (StorageArea area in _areas.Values)
            area.Empty();
        _bytes = 0;
    }

    internal StorageArea AreaOf(WebStorageKey key)
    {
        if (!_areas.TryGetValue(key, out StorageArea? area))
        {
            area = new StorageArea(this, key, _keeper?.Read(key) ?? []);
            if (_areas.Count >= MaxAreas && ToDrop(static _ => 1) is { } unused)
                Drop(unused);
            _areas.Add(key, area);
            _bytes += area.Bytes;
            area.LastUse = ++_uses;
            MakeRoom(area, 0);
        }
        area.LastUse = ++_uses;
        return area;
    }

    // Lets go of the areas that no page shown uses until so many bytes more fit.
    internal bool MakeRoom(StorageArea area, long more)
    {
        // It was dropped while its page still held it.
        if (_areas.GetValueOrDefault(area.Key) != area)
            return true;
        while (_bytes + more > MaxSiteBytes && BytesOf(area.Key.Site) + more > MaxSiteBytes)
        {
            if (ToDrop(static other => other.Bytes, area, area.Key.Site) is not { } unused)
                return false;
            Drop(unused);
        }
        while (_bytes + more > MaxBytes)
        {
            if (ToDrop(static other => other.Bytes, area) is not { } unused)
                return false;
            Drop(unused);
        }
        return true;
    }

    private long BytesOf(string site) => _areas.Values.Where(area => area.Key.Site == site).Sum(static area => area.Bytes);

    // Of the site that has the most, the area that no page shown uses and that was not used for longest.
    private StorageArea? ToDrop(Func<StorageArea, long> size, StorageArea? except = null, string? site = null)
    {
        StorageArea? found = null;
        long most = -1;
        foreach (IGrouping<string, StorageArea> areas in _areas.Values.GroupBy(static area => area.Key.Site))
        {
            if (site is not null && areas.Key != site || areas.Sum(size) is var held && held < most)
                continue;
            StorageArea? unused = areas
                .Where(area => area != except && !_pages.Exists(page => page.Uses(area.Key)))
                .MinBy(static area => area.LastUse);
            if (unused is not null && (held > most || unused.LastUse < found!.LastUse))
                (found, most) = (unused, held);
        }
        return found;
    }

    private void Drop(StorageArea area)
    {
        _areas.Remove(area.Key);
        _bytes -= area.Bytes;
    }

    internal void Changed(
        StorageArea area,
        long more,
        WebStorageChange change,
        object? source,
        Func<KeyValuePair<string, string>[]> copy
    )
    {
        if (_areas.GetValueOrDefault(area.Key) != area)
            return;
        _bytes += more;
        if (change.Key is { } name)
            _keeper?.Change(area.Key, name, change.NewValue, copy);
        else
            _keeper?.Clear(area.Key);
        foreach (WebPage page in _pages)
            page.HearStorage(area.Key, change, source);
    }

    // The pages that hear of changes, from when they are made until they are disposed.
    internal void Add(WebPage page) => _pages.Add(page);

    internal void Remove(WebPage page) => _pages.Remove(page);
}
