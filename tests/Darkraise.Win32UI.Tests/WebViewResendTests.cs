using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Controls.Web;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Tests;

// The question whether a form is sent again, without its box: what it asks, what answers it, and when it is not asked. The
// messages of a page's script wait for a held key as it does.
public sealed class WebViewResendTests : IDisposable
{
    private readonly SynchronizationContext? _outer = SynchronizationContext.Current;
    private readonly List<(string Text, string Title, uint Type)> _asked = [];
    private int _answer;
    private int _keysWaiting;

    // Long, so that a slow machine is not taken for a key that stays down.
    private TimeSpan _keyWait = TimeSpan.FromSeconds(30);
    private Func<KeyCode, bool> _isPressed = _ => false;

    public WebViewResendTests() => SynchronizationContext.SetSynchronizationContext(new SynchronizationContext());

    public void Dispose() => SynchronizationContext.SetSynchronizationContext(_outer);

    private bool Ask(string address = "https://shop.test/buy?card=1234") => Host().ConfirmResend(address);

    private WebViewHost Host() =>
        new(() => { }, _ => false, () => throw new InvalidOperationException("A window was asked for."))
        {
            ShowBox = (text, title, type) =>
            {
                _asked.Add((text, title, type));
                return _answer;
            },
            DeliverKeys = () => _keysWaiting-- > 0,
            IsPressed = key => _isPressed(key),
            KeyWait = _keyWait,
        };

    [Theory]
    [InlineData(NativeMethods.IDOK, true)]
    [InlineData(NativeMethods.IDCANCEL, false)]
    [InlineData(0, false)]
    public void Only_the_button_that_is_not_the_default_says_yes(int answer, bool expected)
    {
        _answer = answer;

        Assert.Equal(expected, Ask());

        // The second of two buttons.
        Assert.Equal(NativeMethods.MB_OKCANCEL | NativeMethods.MB_ICONWARNING | 0x100u, Assert.Single(_asked).Type);
    }

    [Theory]
    [InlineData("https://shop.test/buy?card=1234", "shop.test")]
    [InlineData("http://shop.test:8080/buy", "shop.test:8080")]
    [InlineData("https://user:word@shop.test/", "shop.test")]
    public void The_question_names_the_server_and_nothing_else_of_the_address(string address, string server)
    {
        Ask(address);

        string text = Assert.Single(_asked).Text;
        Assert.Contains($" {server} ", text, StringComparison.Ordinal);
        Assert.DoesNotContain("1234", text, StringComparison.Ordinal);
        Assert.DoesNotContain("word@", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(KeyCode.Enter)]
    [InlineData(KeyCode.Space)]
    public void The_question_waits_for_the_key_that_would_answer_it(KeyCode held)
    {
        int asks = 0;
        _keysWaiting = 2;
        _isPressed = key => key == held && ++asks < 4;

        Ask();

        Assert.Single(_asked);
        Assert.True(asks >= 4);
    }

    [Fact]
    public void A_key_that_stays_down_says_no_and_asks_nothing()
    {
        _answer = NativeMethods.IDOK;
        _isPressed = _ => true;
        _keyWait = TimeSpan.FromMilliseconds(100);

        Assert.False(Ask());

        Assert.Empty(_asked);
    }

    [Theory]
    [InlineData(NativeMethods.IDOK, true)]
    [InlineData(NativeMethods.IDCANCEL, false)]
    public void A_message_of_a_script_waits_for_the_key_that_would_close_it(int answer, bool expected)
    {
        int asks = 0;
        _answer = answer;
        _isPressed = key => key == KeyCode.Enter && ++asks % 4 != 0;
        WebViewHost host = Host();

        Assert.Equal(expected, host.ShowConfirm("Sure?"));
        Assert.Equal(4, asks);
        host.ShowAlert("Hello");
        Assert.Equal(8, asks);

        Assert.Equal(
            [("Sure?", "Message from the page", NativeMethods.MB_OKCANCEL), ("Hello", "Message from the page", 0u)],
            _asked
        );
    }

    [Fact]
    public void A_message_says_who_speaks_as_the_host_words_it()
    {
        WebViewHost host = Host();
        string site = "shop.test";
        host.Caption = () => $"Message from {site}";
        host.ShowAlert("One");
        site = "other.test";
        host.ShowConfirm("Two");

        Assert.Equal(["Message from shop.test", "Message from other.test"], _asked.Select(box => box.Title));
    }

    [Fact]
    public void A_key_that_stays_down_cancels_the_messages_of_a_script()
    {
        _answer = NativeMethods.IDOK;
        _isPressed = _ => true;
        _keyWait = TimeSpan.FromMilliseconds(100);

        Assert.False(Host().ShowConfirm("Sure?"));
        Host().ShowAlert("Hello");
        Assert.Null(Host().ShowPrompt("Name?", "me"));

        Assert.Empty(_asked);
    }
}
