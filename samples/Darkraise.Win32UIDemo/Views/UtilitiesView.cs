using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo.ViewModels;

namespace Darkraise.Win32UIDemo.Views;

public class UtilitiesView : ViewBase<UtilitiesViewModel>
{
    protected override Control BuildView(UtilitiesViewModel vm)
    {
        return View.ScrollViewer(
            View.Stack(Orientation.Vertical, 24,
                View.Label("Utilities").FontSize(FontSize.Xl).Bold(),
                View.Label("Small helpers — Clipboard, Timer, Marquee, Highlight, DownloadTrigger.").Muted(),
                View.Divider(),

                View.Label("Clipboard").FontSize(FontSize.Lg).Bold(),
                View.Label("Read-only text + copy button. Writes to the system clipboard.").Muted(),
                new Clipboard { Text = "https://darkraise.dev/share/abc123" },

                View.Divider(),
                View.Label("Timer").FontSize(FontSize.Lg).Bold(),
                View.Label("Countdown / count-up display. Use Start / Pause / Reset.").Muted(),
                BuildTimer(),

                View.Divider(),
                View.Label("Marquee").FontSize(FontSize.Lg).Bold(),
                View.Label("Continuously scrolling text ticker.").Muted(),
                new Marquee
                {
                    Text = "Breaking — Win32UI now ships 122+ controls. Theme any axis live.   ",
                    PixelsPerSecond = 40,
                    Width = 520,
                    Height = 24,
                },

                View.Divider(),
                View.Label("Highlight").FontSize(FontSize.Lg).Bold(),
                View.Label("Text with a matched substring highlighted in primary accent.").Muted(),
                new Highlight { Text = "The quick brown fox jumps over the lazy dog", Query = "brown", Width = 520 },

                View.Divider(),
                View.Label("DownloadTrigger").FontSize(FontSize.Lg).Bold(),
                View.Label("Button that fires DownloadRequested with a filename + byte[] payload.").Muted(),
                new DownloadTrigger { Text = "Download notes.txt", FileName = "notes.txt", Data = System.Text.Encoding.UTF8.GetBytes("Hello from Darkraise.") },

                View.Spacer(16)
            ).Padding(24)
        );
    }

    private static Control BuildTimer()
    {
        var t = new Darkraise.Win32UI.Controls.Timer { Initial = System.TimeSpan.FromMinutes(2), CountingDown = true };
        t.Start();
        var start = new Button { Text = "Start", Variant = ButtonVariant.Primary };
        var pause = new Button { Text = "Pause", Variant = ButtonVariant.Outline };
        var reset = new Button { Text = "Reset", Variant = ButtonVariant.Outline };
        start.Click += () => t.Start();
        pause.Click += () => t.Pause();
        reset.Click += () => t.Reset();
        return View.Stack(Orientation.Vertical, 8,
            t,
            View.Stack(Orientation.Horizontal, 6, start, pause, reset)
        ).Build();
    }
}
