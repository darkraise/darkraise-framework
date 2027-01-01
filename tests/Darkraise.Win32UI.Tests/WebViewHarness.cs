using Darkraise.Imaging.Testing;
using Darkraise.Layout.Text;
using Darkraise.Text.Fonts;
using Darkraise.Web;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Web;
using Darkraise.Win32UI.Layout;

namespace Darkraise.Win32UI.Tests;

// A WebView driven without a window: a manual host for posts and the clock, the box font for text, and recorders in
// place of the clipboard, the select popup, the focus leaving the control and file watching.
internal sealed class WebViewHarness : IDisposable
{
    internal const string Sheet = "<style>* { font-family: WebBox; } body { margin: 0; }</style>";

    private static readonly Lazy<FontFace> BoxFont = new(() =>
        FontFile.Read(File.ReadAllBytes(VerificationAssets.Path("webview/WebBox.ttf"))).Faces[0]
    );

    internal WebViewHarness(int width = 400, int height = 300)
    {
        View = new WebView
        {
            TextMeasurer = new FontFileTextMeasurer(BoxFont.Value),
            Host = Host,
            HwndFreeTooltipForTest = true,
            Modifiers = () => Held,
            CharacterOf = (key, _) => (UsKeyboard(key, (Held & WebModifiers.Shift) != 0), false),
            WakeAfter = delay => WakeAt = Host.Now + delay,
            ClipboardSetter = text =>
            {
                Copied.Add(text);
                return true;
            },
            OpenSelectPopup = (field, at) => Popups.Add((field, at)),
            MoveFocusOut = reverse => FocusLeft.Add(reverse),
            WatchFiles = (files, changed) =>
            {
                Watched = [.. files];
                Changed = changed;
                Watching++;
                return new Unwatch(this);
            },
        };
        View.ArrangeOverride(new Rectangle(0, 0, width, height));
    }

    internal ManualWebHost Host { get; } = new();

    internal WebView View { get; }

    internal WebModifiers Held { get; set; }

    // When the control's timer would wake it.
    internal TimeSpan? WakeAt { get; private set; }

    internal List<string> Copied { get; } = [];

    internal List<(FormFieldState Field, Rectangle At)> Popups { get; } = [];

    internal List<bool> FocusLeft { get; } = [];

    internal IReadOnlyList<string> Watched { get; private set; } = [];

    internal Action? Changed { get; private set; }

    // Watches started and not yet disposed.
    internal int Watching { get; private set; }

    internal WebPage Page => View.Page!;

    internal WebViewHarness Load(string html)
    {
        View.LoadHtml(Sheet + html, AppContext.BaseDirectory);
        Settle();
        return this;
    }

    // Runs queued reads, decodes and posts, then lets the control take what they changed, until nothing is left.
    internal void Settle()
    {
        do
        {
            Host.RunUntilIdle();
            View.Pump();
        } while (Host.PendingCount > 0);
    }

    // A watched file changed: the watcher's callback runs and its post is taken.
    internal void Change()
    {
        Changed!();
        Settle();
    }

    internal void Advance(TimeSpan time)
    {
        Host.Advance(time);
        View.Tick();
        Settle();
    }

    // Lets time pass as in a window: a frame tick every 15 ms while the control asks for them, else its timer alone.
    internal void Run(TimeSpan time)
    {
        TimeSpan end = Host.Now + time;
        while (true)
        {
            TimeSpan next = View.IsTicking ? Host.Now + TimeSpan.FromMilliseconds(15) : WakeAt ?? TimeSpan.MaxValue;
            if (next > end)
                break;
            Host.Advance(next - Host.Now);
            View.Tick();
            Settle();
        }
        Host.Advance(end - Host.Now);
    }

    // The characters of a US keyboard's letter, digit and punctuation keys.
    internal static string? UsKeyboard(int key, bool shift)
    {
        const string Digits = ")!@#$%^&*(";
        const string Plain = ";=,-./`";
        const string Shifted = ":+<_>?~";
        return key switch
        {
            >= 0x30 and <= 0x39 => (shift ? Digits[key - 0x30] : (char)key).ToString(),
            >= 0x41 and <= 0x5A => ((char)(shift ? key : key + 32)).ToString(),
            >= 0xBA and <= 0xC0 => (shift ? Shifted : Plain)[key - 0xBA].ToString(),
            _ => null,
        };
    }

    // The centre of an element's box, in the control's coordinates.
    internal (int X, int Y) Centre(string selector)
    {
        Rectangle box = View.BoxOf(selector) ?? throw new InvalidOperationException($"{selector} has no box.");
        return (box.X + box.Width / 2, box.Y + box.Height / 2);
    }

    internal void Click(string selector, MouseButton button = MouseButton.Left) => Click(Centre(selector), button);

    internal void Click((int X, int Y) at, MouseButton button = MouseButton.Left)
    {
        View.OnMouseDown(button, at.X, at.Y);
        View.OnMouseUp(button, at.X, at.Y);
        Settle();
    }

    internal void Move((int X, int Y) at)
    {
        View.OnMouseMove(at.X, at.Y);
        Settle();
    }

    internal bool Key(int virtualKey, WebModifiers modifiers = WebModifiers.None)
    {
        Held = modifiers;
        try
        {
            bool used = View.OnKeyDown(virtualKey);
            Settle();
            return used;
        }
        finally
        {
            Held = WebModifiers.None;
        }
    }

    internal bool Wheel((int X, int Y) at, int delta, KeyModifiers modifiers = KeyModifiers.None, bool horizontal = false)
    {
        bool used = View.OnMouseWheel(new MouseWheelInput(delta, horizontal, modifiers, at.X, at.Y));
        Settle();
        return used;
    }

    public void Dispose() => View.Dispose();

    private sealed class Unwatch(WebViewHarness harness) : IDisposable
    {
        public void Dispose() => harness.Watching--;
    }
}
