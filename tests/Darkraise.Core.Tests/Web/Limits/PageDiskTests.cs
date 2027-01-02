using System.Globalization;
using Darkraise.Layout.Painting;
using Darkraise.Tests.Browser;
using Darkraise.Tests.Web.Fonts;
using Darkraise.Tests.Web.Images;
using Darkraise.Tests.Web.Page;
using Darkraise.Web;
using Darkraise.Web.Networking;
using Microsoft.Win32.SafeHandles;

namespace Darkraise.Tests.Web.Limits;

// Which files of a page are on the disk while it uses them, and what those in memory count while they arrive.
[Trait("Category", "Webview")]
public sealed class PageDiskTests : IDisposable
{
    private const int MiB = 1024 * 1024;
    private const string Picture = "https://site.test/p.png";

    private readonly TemporaryFolder _folder = new();
    private readonly FakeNetwork _network = new();

    public void Dispose() => _folder.Dispose();

    // A file with so many bytes behind its end, which no reader looks at.
    private static byte[] Padded(byte[] file, int length)
    {
        Array.Resize(ref file, length);
        return file;
    }

    private NetworkPage Page(string body, WebLimits? limits = null, string? folder = null)
    {
        _network.Html(FrameSites.Top, $"<!doctype html><body style='margin:0'><script></script>{body}");
        return _network.Page(limits: limits, folder: folder ?? _folder.Path);
    }

    private NetworkPage Open(string body, WebLimits? limits = null, string? folder = null)
    {
        NetworkPage page = Page(body, limits, folder);
        page.Load(new WebNavigation { Address = FrameSites.Top });
        page.Rest();
        return page;
    }

    private static WebImageState State(NetworkPage page) =>
        page.View.Images!.StateOf(page.View.Frame!.Items.OfType<ImageItem>().Single());

    private static IEnumerable<string> Messages(NetworkPage page) => page.Issues.Select(issue => issue.Message);

    [Fact]
    public void The_limit_is_a_gibibyte_and_may_be_nothing()
    {
        Assert.Equal(1_073_741_824, WebLimits.Default.DiskBudget);
        Assert.Equal(0, new WebLimits { DiskBudget = 0 }.DiskBudget);
        Assert.Throws<ArgumentOutOfRangeException>(() => new WebLimits { DiskBudget = -1 });
    }

    [Theory]
    [InlineData(1_048_576, 0)]
    [InlineData(1_048_577, 1_048_577)]
    [InlineData(5_000_000, 5_000_000)]
    public void A_picture_of_more_than_a_mebibyte_is_on_the_disk_until_the_page_closes(int length, long onDisk)
    {
        _network.Give(Picture, "image/png", Padded(WebImageStoreTests.Png(500, 500), length));
        NetworkPage page = Open("<img src=p.png width=100>");
        (PageMemory memory, PageDisk disk) = (page.View.Memory!, page.View.Disk!);

        Assert.Equal(WebImageState.Shown, State(page));
        Assert.Equal(onDisk, disk.Held);
        Assert.InRange(memory.Held, length - onDisk, length - onDisk + 200_000);

        page.Dispose();
        page.Host.RunUntilIdle();
        Assert.Equal((0, 0), (disk.Held, memory.Held));
        Assert.Equal("", _folder.Names);
    }

    [Fact]
    public void A_picture_shown_larger_is_read_from_the_disk_again()
    {
        _network.Give(Picture, "image/png", Padded(WebImageStoreTests.Png(500, 500), 2 * MiB));
        using NetworkPage page = Open("<img id=i src=p.png width=100>");
        ImageItem item = page.View.Frame!.Items.OfType<ImageItem>().Single();
        Assert.Equal(100, page.View.Images!.FrameOf(item)!.Width);

        page.Run("i.width = 500");
        page.Rest();

        item = page.View.Frame!.Items.OfType<ImageItem>().Single();
        Assert.Equal(500, page.View.Images!.FrameOf(item)!.Width);
        Assert.Equal(1, _network.Asked.Count(address => address == Picture));
    }

    [Fact]
    public void A_picture_that_the_disk_has_lost_is_reported()
    {
        // Elsewhere nobody can change a file that is open.
        if (!OperatingSystem.IsLinux())
            return;
        _network.Give(Picture, "image/png", Padded(WebImageStoreTests.Png(500, 500), 2 * MiB));
        using NetworkPage page = Open("<img id=i src=p.png width=100>");
        foreach (string handle in Directory.GetFiles("/proc/self/fd"))
            if (new FileInfo(handle).LinkTarget?.StartsWith(_folder.Path, StringComparison.Ordinal) == true)
            {
                int number = int.Parse(Path.GetFileName(handle), CultureInfo.InvariantCulture);
                using var file = new FileStream(new SafeFileHandle(number, ownsHandle: false), FileAccess.Write);
                file.SetLength(0);
            }

        page.Run("i.width = 500");
        page.Rest();

        Assert.Equal(["Image p.png could not be read again: The file could not be read back from the disk."], Messages(page));
    }

    [Fact]
    public void A_large_font_is_on_the_disk_until_it_is_unpacked()
    {
        byte[] font = Padded(TestFont.Of("abc ", 300).Bytes(), 3 * MiB);
        PageDisk? disk = null;
        long most = 0;
        var stream = new EndingStream(font, () => most = disk!.Held);
        _network.Give("https://site.test/f", asked => new NetworkResponse(asked, 200, stream) { MediaType = "font/ttf" });
        using NetworkPage page = Page(
            "<style>@font-face{font-family:X;src:url(f)}</style><span id=s style='font:100px X'>a</span>"
        );
        page.Load(new WebNavigation { Address = FrameSites.Top });
        disk = page.View.Disk;
        page.Rest();

        Assert.Equal("30", page.Eval("s.getBoundingClientRect().width"));
        Assert.InRange(most, 3 * MiB - 65_536, 3 * MiB);
        Assert.Equal(0, disk!.Held);
    }

    [Fact]
    public void A_folder_that_takes_no_file_leaves_them_in_memory()
    {
        File.WriteAllText(_folder["file"], "");
        _network.Give(Picture, "image/png", Padded(WebImageStoreTests.Png(500, 500), 3 * MiB));
        using NetworkPage page = Open("<img src=p.png width=100>", folder: _folder["file"]);

        Assert.Equal(WebImageState.Shown, State(page));
        Assert.Equal(0, page.View.Disk!.Held);
        Assert.InRange(page.View.Memory!.Held, 3 * MiB, 4 * MiB);
    }

    [Fact]
    public void A_file_that_outgrows_the_disk_goes_on_in_memory()
    {
        _network.Give(Picture, "image/png", Padded(WebImageStoreTests.Png(500, 500), 3 * MiB));
        using NetworkPage page = Open("<img src=p.png width=100>", new WebLimits { DiskBudget = 2 * MiB });

        Assert.Equal(WebImageState.Shown, State(page));
        Assert.Equal(0, page.View.Disk!.Held);
        Assert.InRange(page.View.Memory!.Held, 3 * MiB, 4 * MiB);
    }

    [Fact]
    public void A_picture_that_was_read_leaves_the_disk_for_the_next()
    {
        for (int i = 0; i < 3; i++)
            _network.Give($"https://site.test/{i}.png", "image/png", Padded(WebImageStoreTests.Png(500, 500), 2 * MiB));
        using NetworkPage page = Open("<img src=0.png width=100>", new WebLimits { DiskBudget = 3 * MiB });
        for (int i = 1; i < 3; i++)
        {
            page.Run($"document.body.append(Object.assign(new Image(), {{ src: '{i}.png', width: 100 }}))");
            page.Rest();
        }

        Assert.Equal(2 * MiB, page.View.Disk!.Held);
        Assert.InRange(page.View.Memory!.Held, 1, MiB);
    }

    [Fact]
    public void Frames_have_a_quarter_of_the_disk()
    {
        var disk = new PageDisk(_folder.Path, 1000);
        Assert.True(disk.TryHold(250, isFrame: true));
        Assert.False(disk.TryHold(1, isFrame: true));
        Assert.True(disk.TryHold(750, isFrame: false));
        Assert.False(disk.TryHold(1, isFrame: false));
        disk.Release(250, isFrame: true);
        Assert.True(disk.HasRoom(250, isFrame: true));
    }

    [Fact]
    public void Who_has_a_name_for_the_file_is_its_user_alone()
    {
        var disk = new PageDisk(_folder["new"], 1000);
        using DiskFile file = disk.TryCreate(isFrame: false)!;
        Assert.True(file.TryWrite("abc"u8));
        Assert.False(file.TryWrite(new byte[998]));

        string[] names = Directory.GetFiles(_folder["new"]);
        if (OperatingSystem.IsWindows())
            Assert.Throws<IOException>(() => File.ReadAllBytes(Assert.Single(names)));
        else
        {
            Assert.Empty(names);
            Assert.Equal(
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
                File.GetUnixFileMode(_folder["new"])
            );
        }
        byte[] read = new byte[5];
        Assert.Equal(2, file.ReadAt(1, read));
        Assert.Equal("bc\0\0\0"u8.ToArray(), read);
    }

    [Theory]
    [InlineData("<script src=p.png></script>", 0)]
    [InlineData("<img src=p.png>", 2_000_000)]
    public void What_arrives_counts_and_is_gone_when_the_page_closes_meanwhile(string body, long onDisk)
    {
        var stream = new HaltingStream(Padded(WebImageStoreTests.Png(500, 500), 2_500_000));
        _network.Give(Picture, asked => new NetworkResponse(asked, 200, stream) { MediaType = "image/png" });
        NetworkPage page = Page(body);
        _ = page.View.LoadAsync(new WebNavigation { Address = FrameSites.Top });
        page.Host.RunUntilIdle();
        page.View.Update();
        (PageMemory memory, PageDisk disk) = (page.View.Memory!, page.View.Disk!);

        Assert.InRange(disk.Held, onDisk, onDisk == 0 ? 0 : 2_500_000);
        Assert.InRange(memory.Held, onDisk == 0 ? 2_500_000 : 1, onDisk == 0 ? 6 * MiB : 300_000);

        page.Dispose();
        page.Host.RunUntilIdle();
        Assert.True(SpinWait.SpinUntil(() => memory.Held == 0 && disk.Held == 0, TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void A_script_past_the_memory_of_the_page_is_not_read_on()
    {
        _network.Give("https://site.test/s.js", "text/javascript", new byte[6 * MiB]);
        using NetworkPage page = Open("<script src=s.js></script>", new WebLimits { MemoryBudget = 4 * MiB });

        Assert.Equal(["Script https://site.test/s.js not loaded: The page holds all the memory it may."], Messages(page));
        Assert.InRange(page.View.Memory!.Held, 1, MiB);
    }

    [Fact]
    public void A_picture_that_neither_disk_nor_memory_has_room_for_fails()
    {
        _network.Give(Picture, "image/png", Padded(WebImageStoreTests.Png(500, 500), 6 * MiB));
        using NetworkPage page = Open(
            "<img src=p.png width=100>",
            new WebLimits { MemoryBudget = 4 * MiB, DiskBudget = 2 * MiB }
        );

        Assert.Equal(WebImageState.Broken, State(page));
        Assert.Equal(["Image https://site.test/p.png not loaded: The page holds all the memory it may."], Messages(page));
        Assert.Equal(0, page.View.Disk!.Held);
        Assert.InRange(page.View.Memory!.Held, 1, MiB);
    }

    private sealed class EndingStream(byte[] bytes, Action atEnd) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Position == Length)
                atEnd();
            return ValueTask.FromResult(Read(buffer.Span));
        }
    }

    // Gives its bytes and then no end until the reader gives up.
    private sealed class HaltingStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Position == Length)
                await Task.Delay(Timeout.Infinite, cancellationToken);
            return Read(buffer.Span);
        }
    }
}
