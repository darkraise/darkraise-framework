using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Controls.Web;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Tests;

// The question whether a form is sent again, without its box: what it asks, what answers it, and when it is not asked.
public sealed class WebViewResendTests : IDisposable
{
    private readonly SynchronizationContext? _outer = SynchronizationContext.Current;
    private readonly List<(string Text, string Title, uint Type)> _asked = [];
    private int _answer;
    private int _keysWaiting;
    private Func<KeyCode, bool> _isPressed = _ => false;

    public WebViewResendTests() => SynchronizationContext.SetSynchronizationContext(new SynchronizationContext());

    public void Dispose() => SynchronizationContext.SetSynchronizationContext(_outer);

    private bool Ask(string address = "https://shop.test/buy?card=1234") =>
        new WebViewHost(() => { }, _ => false, () => throw new InvalidOperationException("A window was asked for."))
        {
            ShowBox = (text, title, type) =>
            {
                _asked.Add((text, title, type));
                return _answer;
            },
            DeliverKeys = () => _keysWaiting-- > 0,
            IsPressed = key => _isPressed(key),
            KeyWait = TimeSpan.FromMilliseconds(100),
        }.ConfirmResend(address);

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

        Assert.False(Ask());

        Assert.Empty(_asked);
    }
}
