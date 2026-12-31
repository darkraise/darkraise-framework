using System.Text;
using Darkraise.Browser.Model;
using Darkraise.Web;

namespace Darkraise.Tests.Browser;

// What sites keep with localStorage, in the profile.
[Trait("Category", "Webview")]
public sealed class StorageFilesTests
{
    private const string File = "storage-38612c965a9c4c3575352f4b44d294891db3408ba065e9ac.bin";

    private static readonly WebStorageKey Site = new("https://a.example", "https://www.a.example");
    private static readonly WebStorageKey Other = new("https://b.example", "https://b.example");

    private readonly MemoryProfile _disk = new();
    private readonly ManualClock _clock = new();

    private BrowserProfile Open() => new(_disk, _disk, _disk, act => act(), _clock);

    private (WebStorage Storage, StorageFiles Files, ProfileWriter Writer) Browser(IProfileFolder? folder = null)
    {
        var writer = new ProfileWriter(folder ?? _disk, _clock);
        var files = new StorageFiles(folder ?? _disk, writer, _disk, _clock);
        return (new WebStorage(files), files, writer);
    }

    private string Items(WebStorageKey key) => Text(Browser().Files.Read(key));

    private static string Text(IEnumerable<KeyValuePair<string, string>> items) =>
        string.Join(",", items.Select(item => $"{item.Key}={item.Value}"));

    private string[] FileNames() =>
        [.. _disk.Files.Keys.Where(name => name.StartsWith("storage", StringComparison.Ordinal)).Order()];

    [Fact]
    public async Task It_outlives_the_browser_and_tells_nobody_what_and_whose_it_is()
    {
        BrowserProfile profile = Open();
        StorageArea area = profile.Storage.AreaOf(Site);
        area.Set("token", "secret");
        area.Set("half", "\uD800\0x");
        area.Set("", "");
        area.Set("gone", "1");
        area.Remove("gone");
        await profile.CloseAsync();

        Assert.Equal([File], FileNames());
        string bytes = Encoding.Latin1.GetString(_disk.Files[File]).Replace("\0", "", StringComparison.Ordinal);
        Assert.DoesNotContain("secret", bytes);
        Assert.DoesNotContain("example", bytes);
        area = Open().Storage.AreaOf(Site);
        Assert.Equal(["token", "half", ""], area.Keys);
        Assert.Equal("secret", area.Get("token"));
        Assert.Equal("\uD800\0x", area.Get("half"));
        Assert.Equal(0, Open().Storage.AreaOf(Other).Count);
    }

    [Fact]
    public async Task It_is_written_a_second_after_a_change_and_a_large_one_less_often()
    {
        (WebStorage storage, _, ProfileWriter writer) = Browser();
        StorageArea area = storage.AreaOf(Site);
        area.Set("a", new string('x', 1_000_000));
        Assert.Empty(_disk.Files);
        _clock.Advance(TimeSpan.FromSeconds(1));
        await Until(() => _disk.Files.ContainsKey(File));
        // For what follows the write itself has to be over.
        await writer.FlushAsync();
        byte[] first = _disk.Files[File];

        area.Set("b", "2");
        storage.AreaOf(Other).Set("c", "3");
        _clock.Advance(TimeSpan.FromSeconds(1));
        await Until(() => _disk.Files.Count == 2);
        Assert.Same(first, _disk.Files[File]);
        // 2 MB at 100 KiB a second.
        _clock.Advance(TimeSpan.FromSeconds(20));
        await Until(() => _disk.Files[File] != first);
        Assert.EndsWith(",b=2", Items(Site));
    }

    [Fact]
    public async Task Two_browsers_keep_what_each_of_them_did()
    {
        (WebStorage one, _, ProfileWriter first) = Browser();
        one.AreaOf(Site).Set("a", "1");
        one.AreaOf(Site).Set("b", "1");
        await first.FlushAsync();
        (WebStorage two, _, ProfileWriter second) = Browser();
        two.AreaOf(Site).Set("c", "2");
        two.AreaOf(Site).Remove("a");
        one.AreaOf(Site).Set("b", "3");
        await Task.WhenAll(first.FlushAsync(), second.FlushAsync());
        Assert.Equal("b=3,c=2", Items(Site));

        two.AreaOf(Site).Clear();
        two.AreaOf(Site).Set("d", "4");
        await second.FlushAsync();
        Assert.Equal("d=4", Items(Site));
        two.AreaOf(Site).Clear();
        await second.FlushAsync();
        Assert.Empty(FileNames());
    }

    [Theory]
    [InlineData(-3)]
    [InlineData(30)]
    [InlineData(9)]
    [InlineData(0)]
    public async Task A_file_that_is_cut_is_set_aside(int length)
    {
        (WebStorage storage, _, ProfileWriter writer) = Browser();
        storage.AreaOf(Site).Set("a", "1");
        await writer.FlushAsync();
        byte[] whole = _disk.Files[File];
        byte[] cut = whole[..(length < 0 ? whole.Length + length : length)];
        _disk.Files[File] = cut;

        Assert.Equal("", Items(Site));
        Assert.Same(cut, _disk.Files[File + ".bad"]);
        Assert.False(_disk.Files.ContainsKey(File));

        // The browser that knows what was there writes it anew.
        _disk.Files[File] = cut;
        storage.AreaOf(Site).Set("b", "2");
        await writer.FlushAsync();
        Assert.Equal("a=1,b=2", Items(Site));
    }

    [Fact]
    public async Task A_file_of_another_site_is_not_read()
    {
        (WebStorage storage, _, ProfileWriter writer) = Browser();
        storage.AreaOf(Site).Set("a", "1");
        await writer.FlushAsync();
        _disk.Files[StorageFiles.NameOf(Other)] = _disk.Files[File];
        Assert.Equal("", Items(Other));
    }

    [Fact]
    public async Task What_the_disk_did_not_take_is_written_with_the_next_change()
    {
        (WebStorage storage, StorageFiles files, ProfileWriter writer) = Browser();
        storage.AreaOf(Site).Set("a", "1");
        _disk.WriteFailure = new IOException("full");
        await writer.FlushAsync();
        storage.AreaOf(Site).Set("b", "2");
        await writer.FlushAsync();
        Assert.Empty(_disk.Files);
        Assert.Equal("a=1,b=2", Text(files.Read(Site)));
        _disk.WriteFailure = null;
        storage.AreaOf(Site).Remove("a");
        await writer.FlushAsync();
        Assert.Equal("b=2", Items(Site));
    }

    [Fact]
    public async Task Clearing_with_the_cookies_leaves_no_file_and_nothing_in_memory()
    {
        BrowserProfile profile = Open();
        StorageArea area = profile.Storage.AreaOf(Site);
        area.Set("a", "1");
        await profile.Writer.FlushAsync();
        _disk.Files["storage-1.bin.bad"] = [1];
        area.Set("b", "2");

        Assert.True(await profile.ClearAsync(BrowsingData.Cookies));
        Assert.Empty(FileNames());
        Assert.Equal(0, area.Count);
        area.Set("c", "3");
        await profile.CloseAsync();
        Assert.Equal("c=3", Items(Site));
    }

    [Fact]
    public async Task What_could_not_be_deleted_counts_as_gone_and_is_deleted_later()
    {
        BrowserProfile profile = Open();
        profile.Storage.AreaOf(Site).Set("a", "1");
        profile.Storage.AreaOf(Other).Set("a", "1");
        await profile.Writer.FlushAsync();
        _disk.DeleteFailure = new IOException("held");
        Assert.False(await profile.ClearAsync(BrowsingData.Cookies));
        Assert.Equal(2, FileNames().Length);
        Assert.Equal(0, profile.Storage.AreaOf(Site).Count);
        profile.Storage.AreaOf(Site).Set("b", "2");
        await profile.Writer.FlushAsync();
        _disk.DeleteFailure = null;
        await profile.Writer.FlushAsync();
        Assert.Equal([File], FileNames());
        Assert.Equal("b=2", Items(Site));
    }

    [Fact]
    public async Task Clearing_at_the_end_keeps_nothing_that_a_page_does_meanwhile()
    {
        BrowserProfile profile = Open();
        profile.Settings.Change(values => values with { ClearsOnExit = true });
        StorageArea area = profile.Storage.AreaOf(Site);
        area.Set("a", "1");
        await profile.Writer.FlushAsync();
        Task close = profile.CloseAsync();
        area.Set("b", "2");
        await close;
        area.Set("c", "3");
        await profile.Writer.FlushAsync();
        Assert.Empty(FileNames());

        // The browser broke off before it cleared.
        (WebStorage storage, _, ProfileWriter writer) = Browser();
        storage.AreaOf(Site).Set("a", "1");
        await writer.FlushAsync();
        profile = Open();
        Assert.Equal(0, profile.Storage.AreaOf(Site).Count);
        await profile.Writer.FlushAsync();
        Assert.Empty(FileNames());
    }

    [Fact]
    public async Task The_files_written_longest_ago_make_room()
    {
        (WebStorage storage, _, ProfileWriter writer) = Browser();
        string big = new('x', 2_600_000);
        WebStorageKey[] keys = [.. Enumerable.Range(0, 11).Select(i => new WebStorageKey($"https://{i}.example", "o"))];
        foreach (WebStorageKey key in keys)
        {
            storage.AreaOf(key).Set("k", big);
            await writer.FlushAsync();
        }
        Assert.Equal(10, FileNames().Length);
        Assert.Equal("", Items(keys[0]));
        Assert.Equal(big.Length + 2, Items(keys[1]).Length);
    }

    [Fact]
    public async Task A_site_with_many_origins_does_not_delete_the_file_of_another_site()
    {
        (WebStorage storage, _, ProfileWriter writer) = Browser();
        storage.AreaOf(Other).Set("token", "secret");
        await writer.FlushAsync();
        for (int run = 0; run < 2; run++)
        {
            (storage, _, writer) = Browser();
            for (int i = 0; i < 11; i++)
            {
                storage.AreaOf(new("https://evil.test", $"https://{run}-{i}.evil.test")).Set("k", new('x', 2_600_000));
                await writer.FlushAsync();
            }
        }
        Assert.Equal("token=secret", Items(Other));
        Assert.Equal("", Items(new("https://evil.test", "https://1-0.evil.test")));
        Assert.NotEqual("", Items(new("https://evil.test", "https://1-10.evil.test")));
    }

    [Fact]
    public async Task An_area_whose_file_went_is_written_whole_with_its_next_change()
    {
        (WebStorage storage, _, ProfileWriter writer) = Browser();
        storage.AreaOf(Site).Set("a", "1");
        await writer.FlushAsync();
        for (int i = 0; i < StorageFiles.MaxFiles; i++)
            _disk.Write($"storage-{i:d4}.bin", new byte[] { 1 });
        storage.AreaOf(Other).Set("b", "2");
        await writer.FlushAsync();
        Assert.False(_disk.Files.ContainsKey(File));
        storage.AreaOf(Site).Set("c", "3");
        await writer.FlushAsync();
        Assert.Equal("a=1,c=3", Items(Site));
        Assert.Equal(StorageFiles.MaxFiles, FileNames().Length);
    }

    [Fact]
    public async Task An_area_that_is_only_read_counts_as_used()
    {
        (WebStorage storage, _, ProfileWriter writer) = Browser();
        storage.AreaOf(Site).Set("a", "1");
        await writer.FlushAsync();
        byte[] written = _disk.Files[File];
        (storage, _, writer) = Browser();
        storage.AreaOf(Site);
        await writer.FlushAsync();
        Assert.Same(written, _disk.Files[File]);
        _clock.Advance(TimeSpan.FromDays(2));
        (storage, _, writer) = Browser();
        storage.AreaOf(Site);
        await writer.FlushAsync();
        Assert.NotSame(written, _disk.Files[File]);
        Assert.Equal("a=1", Items(Site));
    }

    [Fact]
    public void Names_that_come_and_go_without_end_take_no_memory_without_end()
    {
        var changes = new StorageChanges();
        int whole = 0;
        for (int i = 0; i < 300_000; i++)
        {
            changes.Set($"{i:d6}", null);
            if (!changes.IsTooMuch)
                continue;
            whole++;
            changes.Replace([new("a", "1")]);
        }
        Assert.Equal(2, whole);
        Assert.Equal("a=1", Text(changes.Over(new() { ["b"] = "2" })));
    }

    [Fact]
    public async Task A_folder_of_the_disk_lists_and_clears_them()
    {
        using var disk = new TemporaryFolder();
        var folder = new ProfileFolder(disk["Browser"]);
        Assert.Empty(folder.List("storage-"));
        (WebStorage storage, StorageFiles files, ProfileWriter writer) = Browser(folder);
        storage.AreaOf(Site).Set("a", "1");
        folder.Write("settings.json", "{}"u8.ToArray());
        await writer.FlushAsync();
        ProfileEntry entry = Assert.Single(folder.List("storage-"));
        Assert.Equal((File, new FileInfo(disk["Browser/" + File]).Length), (entry.Name, entry.Bytes));
        Assert.True(entry.Written > new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        await files.ClearAsync();
        Assert.Empty(folder.List("storage-"));
        Assert.NotNull(folder.Read("settings.json"));
    }

    private static async Task Until(Func<bool> isSo)
    {
        for (int i = 0; i < 1000 && !isSo(); i++)
            await Task.Delay(10, TestContext.Current.CancellationToken);
        Assert.True(isSo());
    }
}
