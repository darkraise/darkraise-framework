using Darkraise.Win32UI.Automation;
using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Tests.Automation.Input;

[Collection("InputSink")]
public sealed class WindowInputKeyTests : IDisposable
{
    const nint Top = 0x100;
    const nint Edit = 0x200;
    const nint Elsewhere = 0x900;

    readonly RecordingWindowInputSink _sink = new();
    readonly WindowHandle _window = new(Top);

    public WindowInputKeyTests()
    {
        _sink.Add(Top, 0, new AutoRect(0, 0, 200, 100));
        _sink.Add(Edit, Top, new AutoRect(10, 10, 100, 30));
        _sink.Add(Elsewhere, 0, new AutoRect(300, 0, 400, 100));
        _sink.Focus = Edit;
    }

    public void Dispose() => _sink.Dispose();

    [Fact]
    public void SendText_PostsOneCharPerCodeUnitToTheFocusWindow()
    {
        var receiver = WindowInput.SendText(_window, "a😀");

        Assert.Equal(new WindowHandle(Edit), receiver);
        Assert.Equal([0x61, 0xD83D, 0xDE00], Chars(Edit));
        Assert.Equal(3, _sink.Posts.Count());

        _sink.Calls.Clear();
        _sink.Focus = Elsewhere;
        WindowInput.SendText(_window, "a😀");

        Assert.Equal([0x61, 0xD83D, 0xDE00], Chars(Top));
        Assert.Equal(3, _sink.Posts.Count());
    }

    [Fact]
    public void HoldsFocus_OnlyWhenTheWindowItselfHasIt()
    {
        _sink.Focus = Top;
        Assert.True(WindowInput.HoldsFocus(_window));

        foreach (var focus in new nint[] { Edit, Elsewhere, 0 })
        {
            _sink.Focus = focus;
            Assert.False(WindowInput.HoldsFocus(_window));
        }

        // No focus window and no window are both 0, which must not read as "it has the focus".
        Assert.False(WindowInput.HoldsFocus(default));
    }

    [Fact]
    public void SendText_LineBreaksAreOneReturn()
    {
        WindowInput.SendText(_window, "a\r\nb\nc\rd");

        Assert.Equal([0x61, 13, 0x62, 13, 0x63, 13, 0x64], Chars(Edit));
    }

    [Fact]
    public void SendKeys_PlainKeyPostsDownAndUpWithItsBits()
    {
        WindowInput.SendKeys(_window, "Enter");

        var posts = _sink.Posts.ToList();
        Assert.Equal(
            [(NativeConstants.WM_KEYDOWN, (nint)KeyCode.Enter), (NativeConstants.WM_KEYUP, (nint)KeyCode.Enter)],
            posts.Select(p => (p.Message, p.WParam))
        );
        Assert.All(posts, p => Assert.Equal(Edit, p.Hwnd));
        var scan = NativeMethods.MapVirtualKeyW((uint)KeyCode.Enter, 0) & 0xFF;
        Assert.Equal(1, Bits(posts[0].LParam, 0, 16));
        Assert.Equal(scan, (uint)Bits(posts[0].LParam, 16, 8));
        Assert.Equal(0, Bits(posts[0].LParam, 24, 1));
        Assert.Equal(0, Bits(posts[0].LParam, 30, 2));
        Assert.Equal((long)posts[0].LParam | 0xC0000000L, (long)posts[1].LParam);
        var wait = Assert.Single(_sink.Calls, c => c.Member == "Wait");
        Assert.Equal(Math.Max(AutomationSettings.Keyboard.KeySpeed, 40), wait.Ms);
        Assert.Equal("Wait", _sink.Calls[1].Member);

        _sink.Calls.Clear();
        WindowInput.SendKeys(_window, "Right");

        Assert.All(_sink.Posts, p => Assert.Equal(1, Bits(p.LParam, 24, 1)));
    }

    [Fact]
    public void SendKeys_CountedPressRepeats()
    {
        WindowInput.SendKeys(_window, "{Tab 3}");

        Assert.Equal(
            Enumerable.Repeat(new[] { NativeConstants.WM_KEYDOWN, NativeConstants.WM_KEYUP }, 3).SelectMany(m => m),
            _sink.Posts.Select(p => p.Message)
        );
        Assert.All(_sink.Posts, p => Assert.Equal((nint)KeyCode.Tab, p.WParam));
    }

    [Fact]
    public void SendKeys_CancelledDuringTheHoldStillPostsTheUp()
    {
        using var cancel = new CancellationTokenSource();
        _sink.CancelAfter(0, cancel);

        Assert.ThrowsAny<OperationCanceledException>(() => WindowInput.SendKeys(_window, "Enter", cancel.Token));

        var last = _sink.Posts.Last();
        Assert.Equal((NativeConstants.WM_KEYUP, (nint)KeyCode.Enter), (last.Message, last.WParam));
    }

    [Fact]
    public void SendKeys_QuotedTextGoesAsText()
    {
        WindowInput.SendKeys(_window, "\"hi\"");

        Assert.Equal([0x68, 0x69], Chars(Edit));
        Assert.All(_sink.Posts, p => Assert.Equal(NativeConstants.WM_CHAR, p.Message));
    }

    [Fact]
    public void SendKeys_UnknownKeyThrowsBeforePosting()
    {
        var expected = Assert.ThrowsAny<ArgumentException>(() => KeyExpression.ParseSequence("Enter NoSuchKey"));

        var thrown = Assert.ThrowsAny<ArgumentException>(() => WindowInput.SendKeys(_window, "Enter NoSuchKey"));

        Assert.Equal(expected.Message, thrown.Message);
        Assert.Empty(_sink.Calls);
    }

    public static TheoryData<string, WindowInputFailure> Refusals =>
        new()
        {
            { "destroyed", WindowInputFailure.Destroyed },
            { "minimized", WindowInputFailure.Minimized },
            { "hung", WindowInputFailure.NotResponding },
            { "scaled", WindowInputFailure.Scaled },
        };

    [Theory]
    [MemberData(nameof(Refusals))]
    public void Keys_RefusalsThrowBeforePosting(string state, WindowInputFailure reason)
    {
        var set = state switch
        {
            "destroyed" => _sink.Destroyed,
            "minimized" => _sink.Minimized,
            "hung" => _sink.Hung,
            _ => _sink.Scaled,
        };
        set.Add(Top);

        Assert.Equal(reason, Assert.Throws<WindowInputException>(() => WindowInput.SendText(_window, "a")).Reason);
        Assert.Equal(reason, Assert.Throws<WindowInputException>(() => WindowInput.SendKeys(_window, "Enter")).Reason);
        Assert.Empty(_sink.Calls);
    }

    [Fact]
    public void Keys_AccessDeniedSaysElevated()
    {
        _sink.PostResults[0] = NativeMethods.ERROR_ACCESS_DENIED;

        var refused = Assert.Throws<WindowInputException>(() => WindowInput.SendKeys(_window, "Enter"));

        Assert.Equal(WindowInputFailure.AccessDenied, refused.Reason);
        Assert.Contains("elevated", refused.Message);
        Assert.Single(_sink.Posts);
    }

    [Fact]
    public void KeyUpThatFails_Throws()
    {
        _sink.PostResults[1] = NativeMethods.ERROR_INVALID_WINDOW_HANDLE;

        var error = Assert.Throws<WindowInputException>(() => WindowInput.SendKeys(_window, "Enter"));

        Assert.Equal(WindowInputFailure.Destroyed, error.Reason);
        Assert.Equal(2, _sink.Posts.Count());
    }

    [Fact]
    public void SendText_EachCharacterIsAnsweredBeforeTheNext()
    {
        WindowInput.SendText(_window, "ab");

        Assert.Equal(["Post", "RoundTripSlice", "Wait", "Post", "RoundTripSlice", "Wait"], _sink.Calls.Select(c => c.Member));
        Assert.All(_sink.Calls.Where(c => c.Member == "RoundTripSlice"), c => Assert.Equal(Edit, c.Hwnd));
        Assert.All(_sink.Calls.Where(c => c.Member == "Wait"), c => Assert.True(c.Ms >= 10, $"{c.Ms} ms"));
    }

    [Fact]
    public void SendText_CharacterNotAnswered_FailsAsNotResponding()
    {
        _sink.RoundTripResults[0] = false;

        var error = Assert.Throws<WindowInputException>(() => WindowInput.SendText(_window, "ab"));

        Assert.Equal(WindowInputFailure.NotResponding, error.Reason);
        Assert.Single(_sink.Posts);
    }

    [Fact]
    public void SendText_CharacterThatClosesTheWindow_ThrowsDestroyed()
    {
        _sink.RoundTripSliceAnswers = _ =>
        {
            _sink.Destroyed.UnionWith([Top, Edit]);
            return RoundTripAnswer.Failed;
        };

        var error = Assert.Throws<WindowInputException>(() => WindowInput.SendText(_window, "ab"));

        Assert.Equal(WindowInputFailure.Destroyed, error.Reason);
        Assert.Single(_sink.Posts);
    }

    IEnumerable<int> Chars(nint hwnd) =>
        _sink.Posts.Where(p => p.Hwnd == hwnd && p.Message == NativeConstants.WM_CHAR).Select(p => (int)p.WParam);

    static long Bits(nint value, int shift, int width) => ((long)value >> shift) & ((1L << width) - 1);
}
