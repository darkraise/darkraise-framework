using System.Security.Cryptography;
using System.Text;
using Darkraise.Web;

namespace Darkraise.Browser.Model;

/// <summary>
/// What sites keep with <c>localStorage</c>, encrypted, a file for each site and origin with a name that tells neither. Sites keep
/// sign-ins there: the items go nowhere else, into no message either. An area is read when a page first uses it, and written on a
/// thread of the pool about a second after a change; a large one less often. The files of a site hold 20 MiB and all of them 50 MiB:
/// the site that has the most gives room, by the file written longest ago. Members are called on the window's thread.
/// </summary>
/// <param name="folder">The profile.</param>
/// <param name="writer">What writes the files.</param>
/// <param name="box">What encrypts them.</param>
/// <param name="clock">The time.</param>
internal sealed class StorageFiles(IProfileFolder folder, ProfileWriter writer, ISecretBox box, TimeProvider clock)
    : IWebStorageKeeper
{
    // What stands for all of them together where the writer tells what failed.
    internal const string AllName = "storage";

    private const string Prefix = "storage-";
    private const string Suffix = ".bin";

    // How much of a name after the prefix stands for the site, so that its files are known without being read.
    private const int SiteLength = 16;

    internal const int MaxFiles = 1024;

    // A page that changes an item of a large area all the time writes the area whole each time.
    private const double BytesPerSecond = 100 * 1024;
    private static readonly TimeSpan LongestDelay = TimeSpan.FromMinutes(1);

    // An area that is only read is written anew after this, so that it is not taken for one that nobody uses.
    private static readonly TimeSpan UseTime = TimeSpan.FromDays(1);

    private readonly Lock _gate = new();
    private readonly Dictionary<WebStorageKey, Area> _areas = [];

    // Files with what was cleared that the disk did not let go of. They count as gone.
    private readonly HashSet<string> _undeleted = new(StringComparer.Ordinal);
    private bool _isClearing;
    private bool _isEnded;

    // What is known of a file. The gate guards it.
    private sealed class Area(WebStorageKey key)
    {
        public WebStorageKey Key { get; } = key;

        public string FileName { get; } = NameOf(key);

        // What the file held last, for one that is spoiled while the browser runs.
        public Dictionary<string, string> Known { get; set; } = [];

        // Those of the write that is under way.
        public StorageChanges? Writing { get; set; }

        public StorageChanges Waiting { get; set; } = new();

        // The file went to make room, though a page may have the items still.
        public bool IsTrimmed { get; set; }

        public bool IsCleared { get; set; }

        public DateTimeOffset WaitsUntil { get; set; }

        public Dictionary<string, string> Now() => Waiting.Over(Writing?.Over(Known) ?? Known);
    }

    internal static string NameOf(WebStorageKey key) =>
        Prefix + Hash(key.Site, SiteLength / 2) + Hash($"{key.Site}\n{key.Origin}", 16) + Suffix;

    private static string Hash(string text, int bytes) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)).AsSpan(0, bytes));

    private static string SiteOf(string name) => name[Prefix.Length..Math.Min(name.Length, Prefix.Length + SiteLength)];

    /// <summary>Gets whether the name of a file, as the writer tells it, is one of these.</summary>
    internal static bool Has(string name) => name.StartsWith(AllName, StringComparison.Ordinal);

    /// <inheritdoc/>
    public IReadOnlyCollection<KeyValuePair<string, string>> Read(WebStorageKey key)
    {
        string name = NameOf(key);
        lock (_gate)
        {
            if (_areas.TryGetValue(key, out Area? known))
                return known.Now();
            if (_isClearing || _undeleted.Contains(name))
                return [];
        }
        StorageItems? items = null;
        try
        {
            if (folder.Read(name) is { } bytes)
            {
                items = Parse(bytes, key);
                if (items is null)
                    folder.SetAside(name);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // It is there still, and the changes go to what it holds once it can be read.
        }
        var area = new Area(key) { Known = items?.Items ?? [] };
        lock (_gate)
            _areas[key] = area;
        if (items is not null && clock.GetUtcNow() - items.Used > UseTime)
            Save(area);
        return area.Known;
    }

    /// <inheritdoc/>
    public void Change(WebStorageKey key, string name, string? value, Func<KeyValuePair<string, string>[]> all)
    {
        lock (_gate)
        {
            if (_isEnded)
                return;
            Area area = AreaOf(key);
            if (area.IsTrimmed)
                area.Waiting.Replace(all());
            else
                area.Waiting.Set(name, value);
            area.IsTrimmed = false;
            if (area.Waiting.IsTooMuch)
                area.Waiting.Replace(all());
            Save(area);
        }
    }

    /// <inheritdoc/>
    public void Clear(WebStorageKey key)
    {
        lock (_gate)
        {
            if (_isEnded)
                return;
            Area area = AreaOf(key);
            area.Waiting.Replace([]);
            area.IsTrimmed = false;
            Save(area);
        }
    }

    /// <summary>Deletes all files at once. The storage of the pages is to be cleared before.</summary>
    /// <param name="isLast">Whether the browser ends, so that nothing that pages do meanwhile is kept.</param>
    /// <returns>A task that ends when they are gone, or when that has failed: they count as gone then, and are tried again.</returns>
    public Task ClearAsync(bool isLast = false)
    {
        lock (_gate)
        {
            foreach (Area area in _areas.Values)
                area.IsCleared = true;
            _areas.Clear();
            _isClearing = true;
            _isEnded |= isLast;
        }
        return writer.RunAsync(AllName, DeleteAll);
    }

    private Area AreaOf(WebStorageKey key)
    {
        if (!_areas.TryGetValue(key, out Area? area))
            _areas[key] = area = new Area(key);
        return area;
    }

    private void Save(Area area)
    {
        TimeSpan delay = area.WaitsUntil - clock.GetUtcNow();
        delay = delay > LongestDelay ? LongestDelay : delay;
        writer.Save(area.FileName, () => Write(area), delay > ProfileWriter.Delay ? delay : ProfileWriter.Delay);
    }

    private StorageItems? Parse(byte[] bytes, WebStorageKey key) =>
        box.Open(bytes) is { } open && StorageItems.Read(open) is { } items && items.Key == key ? items : null;

    private void Write(Area area)
    {
        StorageChanges changes;
        Dictionary<string, string> known;
        lock (_gate)
        {
            if (area.IsCleared)
                return;
            changes = area.Waiting;
            (area.Writing, area.Waiting, known) = (changes, new StorageChanges(), area.Known);
        }
        try
        {
            int length = 0;
            Dictionary<string, string> items;
            using (ProfileLock.Take(folder))
            {
                DeleteIfCleared(area.FileName);
                items = changes.Over(Current(area, known));
                // Two browsers together may have put more there than one lets a site keep.
                if (items.Sum(item => 2L * (item.Key.Length + item.Value.Length)) > WebStorage.MaxAreaBytes)
                    items = changes.Over([]);
                if (items.Count == 0)
                    folder.Delete(area.FileName);
                else
                {
                    byte[] bytes = box.Close(new StorageItems(area.Key, clock.GetUtcNow(), items).ToBytes());
                    length = bytes.Length;
                    folder.Write(area.FileName, bytes);
                    Trim(area.FileName);
                }
            }
            lock (_gate)
            {
                (area.Known, area.Writing) = (items, null);
                area.WaitsUntil = clock.GetUtcNow() + TimeSpan.FromSeconds(length / BytesPerSecond);
            }
        }
        catch
        {
            lock (_gate)
            {
                changes.Add(area.Waiting);
                (area.Waiting, area.Writing) = (changes, null);
            }
            throw;
        }
    }

    private void DeleteIfCleared(string name)
    {
        lock (_gate)
            if (!_isClearing && !_undeleted.Contains(name))
                return;
        folder.Delete(name);
        lock (_gate)
            _undeleted.Remove(name);
    }

    private Dictionary<string, string> Current(Area area, Dictionary<string, string> known)
    {
        if (folder.Read(area.FileName) is not { } bytes)
            return [];
        if (Parse(bytes, area.Key) is not { } read)
        {
            folder.SetAside(area.FileName);
            return known;
        }
        // The texts that did not change are in memory once.
        foreach ((string name, string value) in known)
            if (read.Items.TryGetValue(name, out string? same) && same == value)
                read.Items[name] = value;
        return read.Items;
    }

    // Deletes files when there are too many, with those set aside.
    private void Trim(string written)
    {
        List<ProfileEntry> files = [.. Files().OrderBy(file => file.Written)];
        while (FileToDelete(files, written) is { } file)
        {
            folder.Delete(file.Name);
            files.Remove(file);
            lock (_gate)
                foreach (Area area in _areas.Values)
                    if (area.FileName == file.Name)
                    {
                        if (!area.Waiting.IsEmpty)
                            area.Waiting.Replace(area.Now());
                        (area.Known, area.IsTrimmed) = ([], true);
                    }
        }
    }

    // Of the site that has the most, the file written longest ago; null when all is within its limits.
    private static ProfileEntry? FileToDelete(List<ProfileEntry> files, string written)
    {
        ILookup<string, ProfileEntry> sites = files.ToLookup(file => SiteOf(file.Name));
        bool isFull = files.Sum(file => file.Bytes) > WebStorage.MaxBytes;
        bool isMany = files.Count > MaxFiles;
        if (!isFull && !isMany)
            return sites[SiteOf(written)] is var own && own.Sum(file => file.Bytes) > WebStorage.MaxSiteBytes
                ? OldestOf(own)
                : null;
        return sites
            .OrderByDescending(site => isFull ? site.Sum(file => file.Bytes) : site.Count())
            .Select(OldestOf)
            .FirstOrDefault(file => file is not null);

        ProfileEntry? OldestOf(IEnumerable<ProfileEntry> site) =>
            site.Where(file => file.Name != written).Select(file => (ProfileEntry?)file).FirstOrDefault();
    }

    // A file with the one set aside and the rest of a write that broke off counts as one.
    private IEnumerable<ProfileEntry> Files() =>
        folder
            .List(Prefix)
            .Where(file => file.Name.Contains(Suffix, StringComparison.Ordinal))
            .GroupBy(file => file.Name[..(file.Name.IndexOf(Suffix, StringComparison.Ordinal) + Suffix.Length)])
            .Select(files => new ProfileEntry(files.Key, files.Sum(file => file.Bytes), files.Max(file => file.Written)));

    private void DeleteAll()
    {
        try
        {
            string[] names = [.. Files().Select(file => file.Name)];
            lock (_gate)
            {
                _undeleted.UnionWith(names);
                _isClearing = false;
            }
        }
        catch
        {
            writer.Save(AllName, DeleteAll);
            throw;
        }
        DeleteCleared();
    }

    private void DeleteCleared()
    {
        try
        {
            string[] names;
            lock (_gate)
                names = [.. _undeleted];
            Exception? failure = null;
            using (ProfileLock.Take(folder))
                foreach (string name in names)
                    try
                    {
                        DeleteIfCleared(name);
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        failure = e;
                    }
            if (failure is not null)
                throw new IOException("A site's data could not be deleted.", failure);
        }
        catch
        {
            writer.Save(AllName, DeleteCleared);
            throw;
        }
    }
}
