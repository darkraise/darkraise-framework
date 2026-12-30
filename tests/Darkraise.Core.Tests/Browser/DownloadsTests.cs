using System.Collections.Concurrent;
using System.Text;
using Darkraise.Browser.Model;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Browser;

[Trait("Category", "Webview")]
public sealed class DownloadsTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private readonly MemoryProfile _disk = new();
    private readonly ManualClock _clock = new();
    private readonly ProfileWriter _writer;

    // What waits for the window's thread, which is that of the test.
    private readonly BlockingCollection<Action> _posted = [];

    public DownloadsTests() => _writer = new ProfileWriter(_disk, _clock);

    public void Dispose()
    {
        _folder.Dispose();
        _posted.Dispose();
    }

    // A body that gives what the test puts into it, and ends or breaks when that says so.
    private sealed class Body : Stream
    {
        private readonly BlockingCollection<object?> _parts = [];

        private int _reads;

        public bool IsDisposed { get; private set; }

        public void Put(object? part) => _parts.Add(part);

        // Waits until what was put before is written, which is before the next read.
        public void WaitForRead(int number) => Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref _reads) >= number, 30_000));

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _reads);
            object? part = await Task.Run(() => _parts.Take(cancellationToken), cancellationToken);
            if (part is Exception error)
                throw error;
            byte[] bytes = (byte[]?)part ?? [];
            bytes.CopyTo(buffer);
            return bytes.Length;
        }

        protected override void Dispose(bool disposing)
        {
            IsDisposed = true;
            base.Dispose(disposing);
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private Downloads Open() => new(_disk, _writer, _clock, _disk, _posted.Add);

    private static NetworkResponse Answer(string text, string address = "https://a.example/x") =>
        new(address, 200, new MemoryStream(Encoding.UTF8.GetBytes(text))) { Length = Encoding.UTF8.GetByteCount(text) };

    private void RunUntil(Func<bool> isDone)
    {
        while (!isDone())
        {
            Assert.True(_posted.TryTake(out Action? act, TimeSpan.FromSeconds(30)), "Nothing was posted.");
            act();
        }
    }

    private void Finish(DownloadItem item) => RunUntil(() => item.State != DownloadState.Running);

    [Fact]
    public async Task A_file_gets_its_name_when_it_is_whole_and_marked()
    {
        Downloads downloads = Open();
        var body = new Body();
        var changed = new List<DownloadItem>();
        int listChanges = 0;
        downloads.ItemChanged += (_, e) => changed.Add(e.Item);
        downloads.Changed += (_, _) => listChanges++;

        DownloadItem item = downloads.Start(
            new NetworkResponse("https://me:pw@a.example/f?token=1#x", 200, body) { Length = 5 },
            _folder["new"],
            @"..\a:b.txt"
        );

        Assert.Equal((DownloadState.Running, 1, 1), (item.State, downloads.RunningCount, listChanges));
        Assert.Equal(Path.Combine(_folder["new"], "a_b.txt"), item.Path);
        Assert.Equal("a_b.txt.part", Path.GetFileName(Assert.Single(Directory.GetFiles(_folder["new"]))));
        body.Put("abc"u8.ToArray());
        body.Put("de"u8.ToArray());
        body.Put(null);
        Finish(item);

        Assert.Equal("abcde", File.ReadAllText(item.Path));
        Assert.Equal("a_b.txt", Path.GetFileName(Assert.Single(Directory.GetFiles(_folder["new"]))));
        Assert.Equal(
            (DownloadState.Finished, 5L, 5L, _clock.GetUtcNow()),
            (item.State, item.BytesReceived, item.BytesExpected, item.Ended)
        );
        Assert.Equal("https://a.example/f?token=1#x", item.Address);
        Assert.Equal((item.Path + ".part", "https://a.example/f"), Assert.Single(_disk.Marks));
        Assert.Equal((item, true, 1), (changed[^1], body.IsDisposed, listChanges));

        await _writer.FlushAsync();
        DownloadItem kept = Assert.Single(Open().Items);
        Assert.Equal((item.Path, item.State, item.Address, 5L), (kept.Path, kept.State, kept.Address, kept.BytesReceived));
    }

    [Fact]
    public void No_file_is_ever_replaced()
    {
        File.WriteAllText(_folder["a.txt"], "mine");
        File.WriteAllText(_folder["a (1).txt.part"], "mine too");
        Downloads downloads = Open();
        var body = new Body();

        DownloadItem slow = downloads.Start(new NetworkResponse("https://a.example/", 200, body), _folder.Path, "a.txt");
        DownloadItem quick = downloads.Start(Answer("quick"), _folder.Path, "a.txt");
        Assert.Equal((_folder["a (2).txt"], _folder["a (3).txt"]), (slow.Path, quick.Path));
        // Somebody takes the name while the file arrives.
        File.WriteAllText(_folder["a (2).txt"], "theirs");
        body.Put(null);
        Finish(slow);
        Finish(quick);

        Assert.Equal(_folder["a (2) (1).txt"], slow.Path);
        Assert.Equal(
            ("mine", "mine too", "theirs", "", "quick"),
            (
                File.ReadAllText(_folder["a.txt"]),
                File.ReadAllText(_folder["a (1).txt.part"]),
                File.ReadAllText(_folder["a (2).txt"]),
                File.ReadAllText(slow.Path),
                File.ReadAllText(quick.Path)
            )
        );
    }

    [Fact]
    public void One_that_breaks_off_leaves_nothing_and_says_why()
    {
        Downloads downloads = Open();
        var body = new Body();
        DownloadItem broken = downloads.Start(new NetworkResponse("https://a.example/", 200, body), _folder.Path, "a.txt");
        body.Put("abc"u8.ToArray());
        body.Put(new NetworkBodyException(NetworkFailure.ConnectionLost, "The connection to a.example ended."));
        Finish(broken);
        DownloadItem cut = downloads.Start(
            new NetworkResponse("https://a.example/", 200, new MemoryStream([1, 2])) { Length = 3 },
            _folder.Path,
            "b.txt"
        );
        Finish(cut);
        DownloadItem refused = downloads.Start(
            NetworkResponse.Failed("https://a.example/", NetworkFailure.TimedOut, "a.example took too long."),
            _folder.Path,
            "c.txt"
        );
        DownloadItem missing = downloads.Start(
            new NetworkResponse("https://a.example/", 404, Stream.Null),
            _folder.Path,
            "d.txt"
        );
        File.WriteAllText(_folder["file"], "");
        DownloadItem nowhere = downloads.Start(Answer("x"), _folder["file"], "e.txt");

        Assert.All(downloads.Items, item => Assert.Equal(DownloadState.Failed, item.State));
        Assert.Equal(
            [
                "The connection to a.example ended.",
                "The connection ended before the whole file was there.",
                "a.example took too long.",
                "The server gave no file (status 404).",
                "The file could not be written.",
            ],
            new[] { broken, cut, refused, missing, nowhere }.Select(item => item.Reason)
        );
        Assert.Equal("file", _folder.Names);
        Assert.Empty(_disk.Marks);
    }

    [Fact]
    public void The_mark_says_internet_whatever_the_address_is() =>
        Assert.Equal(
            "[ZoneTransfer]\r\nZoneId=3\r\nHostUrl=https://a.example/ZoneId=0\r\n",
            Encoding.ASCII.GetString(WebMarkText.Of("https://a.example/\r\nZoneId=0ü"))
        );

    [Fact]
    public void Each_disk_error_has_a_sentence()
    {
        Assert.Equal("The disk is full.", Downloads.ReasonOf(new IOException("x", unchecked((int)0x80070070))));
        Assert.Equal("The disk is full.", Downloads.ReasonOf(new IOException("x", 28)));
        Assert.Equal("The browser may not write to this folder.", Downloads.ReasonOf(new UnauthorizedAccessException()));
        Assert.Equal("The file could not be written.", Downloads.ReasonOf(new IOException("/home/me")));
    }

    [Fact]
    public async Task The_user_stops_one_and_nothing_is_left_of_it()
    {
        Downloads downloads = Open();
        var body = new Body();
        DownloadItem item = downloads.Start(new NetworkResponse("https://a.example/", 200, body), _folder.Path, "a.txt");
        body.Put("abc"u8.ToArray());
        downloads.Remove(item);
        downloads.RemoveEnded();
        Assert.Single(downloads.Items);

        downloads.Cancel(item);
        Assert.Equal((DownloadState.Cancelled, 0), (item.State, downloads.RunningCount));
        // What is posted late changes nothing.
        Assert.True(_posted.TryTake(out Action? late, TimeSpan.FromSeconds(30)));
        late();
        Assert.Equal((DownloadState.Cancelled, null), (item.State, item.Reason));
        Assert.Equal("", _folder.Names);
        downloads.Cancel(item);

        downloads.Remove(item);
        Assert.Empty(downloads.Items);
        await _writer.FlushAsync();
        Assert.Empty(Open().Items);
    }

    [Fact]
    public void The_list_hears_how_fast_it_goes_and_when_it_stalls()
    {
        Downloads downloads = Open();
        var body = new Body();
        DownloadItem item = downloads.Start(
            new NetworkResponse("https://a.example/", 200, body) { Length = 4000 },
            _folder.Path,
            "a.txt"
        );
        int changes = 0;
        downloads.ItemChanged += (_, _) => changes++;
        void Beat(int quarters)
        {
            for (int i = 0; i < quarters; i++)
            {
                _clock.Advance(TimeSpan.FromMilliseconds(250));
                Assert.True(_posted.TryTake(out Action? act, TimeSpan.FromSeconds(30)));
                act();
            }
        }

        Beat(1);
        body.Put(new byte[1000]);
        body.WaitForRead(2);
        Beat(4);
        Assert.Equal((1000, 1000.0, TimeSpan.FromSeconds(3)), (item.BytesReceived, item.BytesPerSecond, item.Remaining));
        Beat(30);
        Assert.Equal((0.0, null), (item.BytesPerSecond, item.Remaining));
        int before = changes;
        Beat(4);
        Assert.Equal(before, changes);
        downloads.Cancel(item);
    }

    [Fact]
    public async Task The_end_of_the_browser_ends_them_and_so_does_a_crash()
    {
        Downloads downloads = Open();
        DownloadItem item = downloads.Start(new NetworkResponse("https://a.example/", 200, new Body()), _folder.Path, "a.txt");
        await _writer.FlushAsync();
        byte[] running = _disk.Files["downloads.json"];
        // Another browser that starts now leaves it alone.
        Assert.Empty(Open().Items);
        Assert.Equal("a.txt.part", _folder.Names);

        await downloads.StopAsync();
        await _writer.FlushAsync();
        Assert.Equal((DownloadState.Failed, "The browser was closed before the file was there."), (item.State, item.Reason));
        Assert.Equal("", _folder.Names);
        Assert.Equal(DownloadState.Failed, Assert.Single(Open().Items).State);

        _disk.Files["downloads.json"] = running;
        File.WriteAllText(_folder["a.txt.part"], "half");
        DownloadItem crashed = Assert.Single(Open().Items);
        Assert.Equal(
            (DownloadState.Failed, "The browser was closed before the file was there."),
            (crashed.State, crashed.Reason)
        );
        Assert.Equal("", _folder.Names);
    }

    [Fact]
    public async Task Two_hundred_that_ended_are_kept()
    {
        Downloads downloads = Open();
        for (int i = 0; i < 203; i++)
            downloads.Start(
                NetworkResponse.Failed("https://a.example/", NetworkFailure.TimedOut, "No."),
                _folder.Path,
                $"{i}.txt"
            );

        Assert.Equal((200, "202.txt", "3.txt"), (downloads.Items.Count, downloads.Items[0].Name, downloads.Items[^1].Name));
        await _writer.FlushAsync();
        Assert.Equal(200, Open().Items.Count);
        downloads.RemoveEnded();
        await _writer.FlushAsync();
        Assert.Empty(Open().Items);
    }

    [Fact]
    public void An_address_that_holds_the_file_is_not_kept()
    {
        Downloads downloads = Open();
        DownloadItem data = downloads.Start(Answer("x", "data:text/plain,secret"), _folder.Path, "a.txt");
        DownloadItem longOne = downloads.Start(Answer("x", "https://a.example/" + new string('a', 5000)), _folder.Path, "b.txt");
        Finish(data);
        Finish(longOne);

        Assert.Equal(("about:internet", "https://a.example/"), (data.Address, longOne.Address));
        Assert.Equal(
            ["about:internet", "https://a.example/"],
            _disk.Marks.Select(mark => mark.Address).Order(StringComparer.Ordinal)
        );
    }
}
