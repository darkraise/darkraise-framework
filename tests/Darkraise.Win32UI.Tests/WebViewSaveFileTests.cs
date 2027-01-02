using System.Collections.Concurrent;
using Darkraise.Web;
using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Controls.Web;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

// How a view's host saves a file of a page: where the user says, whole or not at all. No dialog opens here.
[Collection("ThemeManager")]
public sealed class WebViewSaveFileTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("darkraise-save-").FullName;
    private readonly QueueContext _context = new();
    private readonly SynchronizationContext? _outer = SynchronizationContext.Current;
    private readonly List<string> _asked = [];
    private readonly List<string> _failures = [];
    private string? _path;
    private int _keysWaiting;
    private TimeSpan _keyWait = TimeSpan.FromSeconds(30);
    private Func<KeyCode, bool> _isPressed = _ => false;

    public WebViewSaveFileTests()
    {
        ThemeManager.Initialize();
        SynchronizationContext.SetSynchronizationContext(_context);
    }

    public void Dispose()
    {
        SynchronizationContext.SetSynchronizationContext(_outer);
        Directory.Delete(_folder, recursive: true);
    }

    private sealed class QueueContext : SynchronizationContext
    {
        public BlockingCollection<(SendOrPostCallback Call, object? State)> Posts { get; } = [];

        public override void Post(SendOrPostCallback d, object? state) => Posts.Add((d, state));

        public void Run(Func<bool> until)
        {
            var limit = DateTime.UtcNow + TimeSpan.FromSeconds(30);
            while (!until())
            {
                Assert.True(DateTime.UtcNow < limit, "nothing came of it");
                if (Posts.TryTake(out var post, 10))
                    post.Call(post.State);
            }
        }
    }

    private WebViewHost Host() =>
        new(() => { }, _ => false, () => throw new InvalidOperationException("A window was asked for."))
        {
            AskWhere = name =>
            {
                _asked.Add(name);
                return _path;
            },
            TellFailure = _failures.Add,
            DeliverKeys = () => _keysWaiting-- > 0,
            IsPressed = key => _isPressed(key),
            KeyWait = _keyWait,
        };

    // Saves the file of a page's link, clicked as the user does.
    private void Save(string name, string text)
    {
        WebViewHost host = Host();
        using var harness = new WebViewHarness();
        harness.Load($"<a style='display:block;height:40px' download='{name}' href='data:text/plain,{text}'>save</a>");
        harness.Page.DispatchPointer(new WebPointerEvent(WebPointerAction.Down, 10, 10, WebPointerButton.Primary));
        harness.Page.DispatchPointer(new WebPointerEvent(WebPointerAction.Up, 10, 10, WebPointerButton.Primary));
        harness.Settle();
        Assert.True(host.SaveFile(Assert.Single(harness.Host.Downloads)));
    }

    [Fact]
    public void The_file_goes_where_the_user_says_and_nowhere_else()
    {
        _path = Path.Combine(_folder, "chosen.txt");
        Save("../page.txt", "bytes");
        _context.Run(() => File.Exists(_path));
        Assert.Equal(["_page.txt"], _asked);
        Assert.Equal("bytes", File.ReadAllText(_path));
        Assert.Equal([_path], Directory.GetFileSystemEntries(_folder));
        Assert.Empty(_failures);
    }

    [Theory]
    [InlineData(KeyCode.Enter)]
    [InlineData(KeyCode.Space)]
    public void The_dialog_waits_for_the_key_that_would_answer_it(KeyCode held)
    {
        int asks = 0;
        _isPressed = key => key == held && ++asks < 4;
        Save("page.txt", "bytes");
        Assert.Single(_asked);
        Assert.True(asks >= 4);
    }

    // A key let go while the page was busy has left its repeats in the queue.
    [Fact]
    public void The_dialog_waits_until_no_key_message_is_left()
    {
        _keysWaiting = 3;
        Save("page.txt", "bytes");
        Assert.Single(_asked);
        Assert.Equal(-1, _keysWaiting);
    }

    [Fact]
    public void A_key_that_stays_down_opens_no_dialog()
    {
        _isPressed = _ => true;
        _keyWait = TimeSpan.FromMilliseconds(100);
        Save("page.txt", "bytes");
        Assert.Empty(_asked);
    }

    [Fact]
    public void A_saved_file_is_marked_as_from_the_web()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows keeps the mark.");
        _path = Path.Combine(_folder, "marked.txt");
        File.WriteAllText(_path, "old");
        Assert.Null(FileReplacement.Write(_path, "new"u8.ToArray()));
        Assert.Equal("[ZoneTransfer]\r\nZoneId=3\r\n", File.ReadAllText(_path + ":Zone.Identifier"));
    }

    [Fact]
    public void A_user_who_says_nowhere_gets_no_file()
    {
        Save("page.txt", "bytes");
        Assert.Single(_asked);
        Assert.Empty(Directory.GetFileSystemEntries(_folder));
        Assert.Empty(_context.Posts);
    }

    [Fact]
    public void A_file_that_is_there_is_replaced_whole()
    {
        _path = Path.Combine(_folder, "old.txt");
        File.WriteAllText(_path, "a much longer text than the new one");
        Assert.Null(FileReplacement.Write(_path, "new"u8.ToArray()));
        Assert.Equal("new", File.ReadAllText(_path));
        Assert.Equal([_path], Directory.GetFileSystemEntries(_folder));
    }

    [Fact]
    public void The_user_is_told_of_a_file_that_could_not_be_written()
    {
        _path = Path.Combine(_folder, "none", "page.txt");
        Save("page.txt", "bytes");
        _context.Run(() => _failures.Count > 0);
        Assert.StartsWith(_path, Assert.Single(_failures), StringComparison.Ordinal);
        Assert.Contains("The file could not be saved: ", _failures[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Nothing_is_left_of_a_file_that_could_not_take_its_name()
    {
        string folder = Directory.CreateDirectory(Path.Combine(_folder, "taken")).FullName;
        File.WriteAllText(Path.Combine(folder, "in.txt"), "x");
        Assert.NotNull(FileReplacement.Write(folder, "new"u8.ToArray()));
        Assert.Equal([folder], Directory.GetFileSystemEntries(_folder));
    }
}
