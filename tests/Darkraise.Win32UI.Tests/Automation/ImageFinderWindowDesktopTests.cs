using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;
using Darkraise.Win32UI.Tests.Automation.Elements;

namespace Darkraise.Win32UI.Tests.Automation;

[Collection("RealMouse")]
public sealed class ImageFinderWindowDesktopTests : IDisposable
{
    // MsaaTestWindow's Save button, in client pixels.
    static readonly AutoRect Button = AutoRect.FromXYWH(10, 50, 80, 25);

    readonly MsaaTestWindow _window = new();

    public void Dispose() => _window.Dispose();

    static CancellationToken Token => TestContext.Current.CancellationToken;

    // The window paints on its own thread; wait until the button is drawn over the white client.
    static ImageData DrawnButton(WindowHandle window)
    {
        var deadline = Environment.TickCount64 + 5000;
        while (true)
        {
            var image = ScreenCapture.CaptureWindow(window, Button);
            if (
                image.Pixels.Any(pixel => (pixel & 0xFFFFFF) != MsaaTestWindow.BackgroundRgb)
                || Environment.TickCount64 > deadline
            )
                return image;
            Thread.Sleep(50);
        }
    }

    [Fact]
    public void TheWindowSearches_ReportTheMatchInScreenCoordinates()
    {
        var window = new WindowHandle(_window.Handle);
        var template = DrawnButton(window);
        var client = window.ClientRectInScreen;
        // Away from the screen origin, a lost client offset shows.
        Assert.NotEqual(0, client.Left);
        var expected = Button.Offset(client.Left, client.Top);
        var sub = AutoRect.FromXYWH(5, 40, 200, 50);
        Check("Find(minScore)", ImageFinder.Find(window, template, 0.99, null, CaptureOptions.Default, Token));
        Check("Find(minScore, sub)", ImageFinder.Find(window, template, 0.99, sub, CaptureOptions.Default, Token));
        Check("Find", ImageFinder.Find(window, template, cancellationToken: Token));
        Check("Find(sub)", ImageFinder.Find(window, template, sub, cancellationToken: Token));
        Check("FindAll", ImageFinder.FindAll(window, template, cancellationToken: Token).FirstOrDefault());
        Check("FindAll(sub)", ImageFinder.FindAll(window, template, sub, cancellationToken: Token).FirstOrDefault());

        // A failure saves what was searched for and in, and says how close the best candidate came.
        void Check(string search, ImageMatch? match)
        {
            if (match?.Rect == expected)
                return;
            var stamp = $"{DateTime.Now:yyyyMMdd-HHmmss-fff}";
            var folder = Path.GetTempPath();
            template.SaveAsPng(Path.Combine(folder, $"image-finder-window-{stamp}-template.png"));
            ScreenCapture.CaptureWindow(window).SaveAsPng(Path.Combine(folder, $"image-finder-window-{stamp}-window.png"));
            var best = ImageFinder.Find(window, template, 0.5, null, CaptureOptions.Default, Token);
            Assert.Fail(
                $"{search}: expected {expected}, got {match?.Rect.ToString() ?? "null"}; best at 0.5: "
                    + $"{best?.Rect.ToString() ?? "none"} scoring {best?.Score:0.0000}; images in {folder}image-finder-window-{stamp}-*.png"
            );
        }
    }
}
