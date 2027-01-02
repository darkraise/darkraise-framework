using System.Text;
using Darkraise.Browser.Model;

namespace Darkraise.Tests.Browser;

// The files of the profile on a disk, and who writes them when.
[Trait("Category", "Webview")]
public sealed class ProfileFilesTests : IDisposable
{
    private readonly TemporaryFolder _disk = new();
    private readonly ManualClock _clock = new();

    public void Dispose() => _disk.Dispose();

    [Fact]
    public void What_pages_left_on_the_disk_is_deleted_and_nothing_else()
    {
        string folder = PageFolder.Of(_disk.Path);
        PageFolder.Empty(folder);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "darkraise-page-1.tmp"), "a picture");
        File.WriteAllText(Path.Combine(folder, "notes.txt"), "the user's");

        PageFolder.Empty(folder);

        Assert.Equal(["notes.txt"], Directory.GetFiles(folder).Select(Path.GetFileName));
    }

    [Fact]
    public void A_folder_is_made_by_the_first_write_and_holds_whole_files()
    {
        var folder = new ProfileFolder(_disk["Darkraise/Browser"]);
        Assert.Null(folder.Read("a.json"));
        folder.Delete("a.json");
        folder.SetAside("a.json");
        Assert.False(Directory.Exists(folder.Path));

        folder.Write("a.json", "one, which is long"u8.ToArray());
        folder.Write("a.json", "two"u8.ToArray());

        Assert.Equal("two", Encoding.UTF8.GetString(folder.Read("a.json")!));
        Assert.Equal(["a.json"], Directory.GetFiles(folder.Path).Select(Path.GetFileName));
    }

    [Fact]
    public void A_file_that_makes_no_sense_is_kept_once_and_goes_with_its_file()
    {
        var folder = new ProfileFolder(_disk.Path);
        folder.Write("a.json", "old"u8.ToArray());
        folder.SetAside("a.json");
        folder.Write("a.json", "new"u8.ToArray());
        folder.SetAside("a.json");

        Assert.Equal("a.json.bad", _disk.Names);
        Assert.Equal("new", File.ReadAllText(_disk["a.json.bad"]));

        folder.Write("a.json", "x"u8.ToArray());
        folder.Delete("a.json");
        Assert.Equal("", _disk.Names);
    }

    [Fact]
    public void A_write_that_fails_leaves_the_file_before_and_no_rest()
    {
        var folder = new ProfileFolder(_disk.Path);
        // A folder has the name, so that the last step cannot be done.
        Directory.CreateDirectory(_disk["a.json/x"]);

        Assert.ThrowsAny<Exception>(() => folder.Write("a.json", "x"u8.ToArray()));

        Assert.Equal("", _disk.Names);
        Assert.True(Directory.Exists(_disk["a.json/x"]));
    }

    [Fact]
    public void A_lock_has_one_holder()
    {
        var folder = new ProfileFolder(_disk.Path);
        IDisposable? hold = folder.TryLock("x");

        Assert.NotNull(hold);
        Assert.Null(new ProfileFolder(_disk.Path).TryLock("x"));
        using (IDisposable? other = folder.TryLock("y"))
            Assert.NotNull(other);
        hold.Dispose();
        using IDisposable? next = folder.TryLock("x");
        Assert.NotNull(next);
    }

    [Fact]
    public async Task Changes_are_gathered_for_a_second_and_the_newest_is_written()
    {
        var memory = new MemoryProfile();
        var writer = new ProfileWriter(memory, _clock);
        int made = 0;
        writer.Save("a", () => [1]);
        writer.Save(
            "a",
            () =>
            {
                made++;
                return [2];
            }
        );
        writer.Save("b", () => [3]);

        _clock.Advance(TimeSpan.FromMilliseconds(999));
        Assert.Equal((0, 0), (made, memory.Files.Count));
        _clock.Advance(TimeSpan.FromMilliseconds(1));
        await writer.FlushAsync();

        Assert.Equal((1, 2, 3), (made, memory.Files["a"][0], memory.Files["b"][0]));
        Assert.Equal(0, _clock.Armed);
    }

    [Fact]
    public async Task A_full_disk_is_told_and_the_change_goes_with_the_next_write()
    {
        var memory = new MemoryProfile { WriteFailure = new IOException("full") };
        var writer = new ProfileWriter(memory, _clock);
        var told = new List<string>();
        writer.Failed = (name, error) =>
        {
            told.Add($"{name}: {error.Message}");
            throw new InvalidOperationException("A bad listener.");
        };
        writer.Save("a", () => [1]);
        writer.Save("b", () => [2]);
        await writer.FlushAsync();

        Assert.Equal(["a: full", "b: full"], told.Order(StringComparer.Ordinal));
        memory.WriteFailure = null;
        await writer.FlushAsync();
        Assert.Equal((1, 2), (memory.Files["a"][0], memory.Files["b"][0]));
    }

    [Fact]
    public async Task A_file_that_is_deleted_is_not_written_by_what_waited()
    {
        var memory = new MemoryProfile();
        memory.Files["a"] = [0];
        memory.Files["a.bad"] = [0];
        var writer = new ProfileWriter(memory, _clock);
        writer.Save("a", () => [1]);

        await writer.DeleteAsync("a");
        await writer.FlushAsync();

        Assert.Empty(memory.Files);
    }

    [Fact]
    public async Task Two_browsers_keep_what_each_of_them_did()
    {
        BrowserProfile Open()
        {
            var fakes = new MemoryProfile();
            return new BrowserProfile(new ProfileFolder(_disk.Path), fakes, fakes, act => act(), _clock);
        }
        BrowserProfile first = Open();
        first.Bookmarks.Add("https://a.example/", "A");
        await first.Writer.FlushAsync();
        BrowserProfile second = Open();
        Assert.Equal((false, true), (first.IsShared, second.IsShared));

        first.Bookmarks.Add("https://b.example/", "B");
        first.Settings.Change(now => now with { RunsScripts = false });
        first.History.Add("https://b.example/", "B");
        second.Bookmarks.Remove(second.Bookmarks.Items[0]);
        second.Bookmarks.Add("https://c.example/", "C");
        second.Settings.Change(now => now with { SendsDoNotTrack = true });
        second.Settings.SetZoom("https://c.example/", 2);
        second.History.Add("https://c.example/", "C");
        await Task.WhenAll(first.Writer.FlushAsync(), second.Writer.FlushAsync());
        first.Bookmarks.Add("https://d.example/", "D");
        await first.CloseAsync();
        await second.CloseAsync();

        BrowserProfile third = Open();
        Assert.False(third.IsShared);
        Assert.Equal(["B", "C", "D"], third.Bookmarks.Items.Select(item => item.Title).Order(StringComparer.Ordinal));
        Assert.Equal(["B", "C"], third.History.Items.Select(item => item.Title).Order(StringComparer.Ordinal));
        Assert.Equal((false, true), (third.Settings.Values.RunsScripts, third.Settings.Values.SendsDoNotTrack));
        Assert.Equal(2, third.Settings.ZoomOf("https://c.example/"));
        await third.CloseAsync();
    }

    [Fact]
    public async Task Many_writers_of_one_file_lose_nothing()
    {
        Task[] browsers =
        [
            .. Enumerable
                .Range(0, 4)
                .Select(browser =>
                    Task.Run(async () =>
                    {
                        var folder = new ProfileFolder(_disk.Path);
                        var writer = new ProfileWriter(folder, _clock);
                        var recent = new RecentFiles(folder, writer, _clock);
                        for (int i = 0; i < 5; i++)
                        {
                            recent.Add($@"C:\{browser}\{i}");
                            await writer.FlushAsync();
                        }
                    })
                ),
        ];
        await Task.WhenAll(browsers);

        var folder = new ProfileFolder(_disk.Path);
        Assert.Equal(20, new RecentFiles(folder, new ProfileWriter(folder, _clock), _clock).Items.Count);
    }

    [Fact]
    public async Task What_one_browser_cleared_the_other_does_not_bring_back()
    {
        var folder = new ProfileFolder(_disk.Path);
        var writer = new ProfileWriter(folder, _clock);
        var first = new VisitHistory(folder, writer, _clock);
        first.Add("https://a.example/", "A");
        await writer.FlushAsync();
        var second = new VisitHistory(folder, writer, _clock);

        await second.ClearAsync();
        first.Add("https://b.example/", "B");
        await writer.FlushAsync();

        Assert.Equal(["B"], new VisitHistory(folder, writer, _clock).Items.Select(item => item.Title));
    }

    [Theory]
    [InlineData("settings.json")]
    [InlineData("bookmarks.json")]
    [InlineData("history.json")]
    [InlineData("recent.json")]
    [InlineData("downloads.json")]
    [InlineData("session.json")]
    public async Task A_file_that_is_cut_is_set_aside_and_the_browser_starts(string name)
    {
        foreach (string content in (string[])["[{\"address\":\"https://a.exa", "", "null", "7", "\"x\"", "\0\0\0\0", "[[[["])
        {
            var memory = new MemoryProfile();
            memory.Files[name] = Encoding.UTF8.GetBytes(content);

            var profile = new BrowserProfile(memory, memory, memory, act => act(), _clock);

            Assert.Equal(new SettingsValues(), profile.Settings.Values);
            Assert.Empty(profile.Bookmarks.Items);
            Assert.Empty(profile.History.Items);
            Assert.Equal(content, Encoding.UTF8.GetString(memory.Files[name + ".bad"]));
            Assert.False(memory.Files.ContainsKey(name));
            await profile.CloseAsync();
        }
    }

    [Fact]
    public async Task A_file_that_is_spoiled_while_the_browser_runs_is_written_anew()
    {
        var memory = new MemoryProfile();
        var writer = new ProfileWriter(memory, _clock);
        var bookmarks = new Bookmarks(memory, writer, _clock);
        bookmarks.Add("https://a.example/", "A");
        await writer.FlushAsync();
        memory.Files["bookmarks.json"] = [1, 2, 3];

        bookmarks.Add("https://b.example/", "B");
        await writer.FlushAsync();

        Assert.Equal(["A", "B"], new Bookmarks(memory, writer, _clock).Items.Select(item => item.Title));
        Assert.Equal([1, 2, 3], memory.Files["bookmarks.json.bad"]);
    }

    [Fact]
    public async Task A_change_that_the_disk_did_not_take_is_kept()
    {
        var memory = new MemoryProfile { WriteFailure = new UnauthorizedAccessException() };
        var writer = new ProfileWriter(memory, _clock);
        var bookmarks = new Bookmarks(memory, writer, _clock);
        bookmarks.Add("https://a.example/", "A");
        await writer.FlushAsync();
        bookmarks.Add("https://b.example/", "B");
        memory.WriteFailure = null;
        await writer.FlushAsync();

        Assert.Equal(["A", "B"], new Bookmarks(memory, writer, _clock).Items.Select(item => item.Title));
    }
}
