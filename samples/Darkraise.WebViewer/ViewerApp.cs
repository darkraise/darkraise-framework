using System.Diagnostics;
using System.Text.RegularExpressions;
using Darkraise.DependencyInjection;
using Darkraise.Layout.Text;
using Darkraise.Mvvm;
using Darkraise.Text.Fonts;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Web;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Samples.WebViewer;

// The viewer: one window showing one page. With --capture it shows the page alone at the given size, runs the
// scenario, waits for the page and its images, writes the window's client area as a PNG and exits (0, or 1 when the
// page or a step failed): what the Windows pixel job compares with Chrome (plan D15).
internal sealed partial class ViewerApp(WebViewerArguments arguments) : DarkraiseApplication
{
    private const int CaptureFrameRoom = 128;
    private static readonly TimeSpan LoadTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan SettleTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan SettleStep = TimeSpan.FromMilliseconds(100);

    // The view shows a scrollbar for a second after its box scrolls; Chrome's captures hide scrollbars.
    private static readonly TimeSpan ScrollbarsHide = TimeSpan.FromMilliseconds(1200);

    private ViewerScreen? _screen;

    protected override void ConfigureServices(IServiceRegistry services) { }

    protected override void Configure(ApplicationConfiguration config)
    {
        config.ApplicationName = "darkraise-webview";
        config.PersistTheme = false;
        if (arguments.ColorScheme is "dark")
            config.Theme = AppTheme.Dark;
        else if (arguments.ColorScheme is "light")
            config.Theme = AppTheme.Light;
        config.WindowWidth = arguments.Width;
        config.WindowHeight = arguments.Height;
        if (arguments.CapturePath is not null)
        {
            // A hidden window may pass the desktop (the hosted runner's is 1024x768) up to the size it asked for at
            // creation, so it asks for room for the frame too; CaptureAsync then sets the client area exactly.
            config.RootWindowShowMode = WindowShowMode.Hidden;
            config.WindowWidth = arguments.Width + CaptureFrameRoom;
            config.WindowHeight = arguments.Height + CaptureFrameRoom;
        }
        config.RootViewModelFactory = _ => _screen = new ViewerScreen();
        DataTemplateBinder.RegisterAot<ViewerScreen, ViewerRootView>();
    }

    protected override void OnStarted(Window rootWindow)
    {
        WebViewerView view = _screen!.View;
        view.HostWindow = rootWindow;
        view.Page.RunsScripts = arguments.RunsScripts;
        rootWindow.Title = Path.GetFileName(arguments.Page);
        view.TitleChanged += title => rootWindow.Title = title;
        rootWindow.PreviewKeyDown += view.HandleKey;
        view.OpenExternal = address => Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })?.Dispose();
        if (arguments.CapturePath is { } capture)
            MessageLoop.BeginInvoke(() => _ = CaptureAndExitAsync(rootWindow, view, capture));
        else
            view.Open(arguments.Page);
    }

    private async Task CaptureAndExitAsync(Window window, WebViewerView view, string capture) =>
        MessageLoop.Exit(await WebCapture.RunAsync(() => CaptureAsync(window, view, capture), Console.Error));

    private async Task CaptureAsync(Window window, WebViewerView view, string capture)
    {
        view.PageOnly = true;
        Native.ResizeClient(window.Handle, arguments.Width, arguments.Height);
        if (Math.Abs(window.DpiScale - 1) > 0.001f)
            throw new InvalidOperationException($"a capture needs the display at 100 % scale, not {window.DpiScale:P0}");

        WebView page = view.Page;
        // The page draws its fields itself, as every capture's comparison needs (plan D15).
        page.UsesLiveEditor = false;
        // A page moves by the time a capture takes, which is not Chrome's.
        page.RunsAnimations = false;
        string? failure = await LoadAsync(page);
        if (failure is not null)
            throw new InvalidOperationException(failure);
        if (arguments.ScenarioPath is { } scenario)
        {
            foreach (var step in WebScenario.Read(scenario))
            {
                using (WebCapture.Limit(step, WebCapture.StepTimeout, () => GiveUp($"{scenario}: the step {step} does not end")))
                    if (await WebScenario.ApplyAsync(page, step) is { } problem)
                        throw new InvalidOperationException($"{scenario}: {problem}");
                await Task.Delay(SettleStep);
            }
            await Task.Delay(ScrollbarsHide);
        }
        await SettleAsync(page);

        byte[] pixels =
            window.CaptureClient(out int width, out int height)
            ?? throw new InvalidOperationException("the window has no client area to capture");
        if (width < arguments.Width || height < arguments.Height)
            throw new InvalidOperationException(
                $"the client area is {width}x{height}, smaller than {arguments.Width}x{arguments.Height}"
            );
        byte[] cropped = Crop(pixels, width, arguments.Width, arguments.Height);
        string? folder = Path.GetDirectoryName(Path.GetFullPath(capture));
        if (folder is not null)
            Directory.CreateDirectory(folder);
        File.WriteAllBytes(capture, CapturePng.Encode(cropped, arguments.Width, arguments.Height));
    }

    private static void GiveUp(string reason)
    {
        Console.Error.WriteLine($"darkraise-webview: {reason}");
        Environment.Exit(1);
    }

    // Loads the page, with the box font for every element when --font-override names one: layout measures that font
    // file, and drawing asks DirectWrite for its family, which the capture job installs.
    private async Task<string?> LoadAsync(WebView page)
    {
        var done = new TaskCompletionSource<string?>();
        page.Loaded += (_, _) => done.TrySetResult(null);
        page.LoadFailed += (_, e) => done.TrySetResult($"{e.Path}: {e.Reason}");
        if (arguments.FontOverride is { } font)
        {
            page.TextMeasurer = new FontFileTextMeasurer(FontFile.Read(File.ReadAllBytes(font)).Faces[0]);
            string family = Path.GetFileNameWithoutExtension(font);
            page.LoadHtml(WithFontSheet(File.ReadAllText(arguments.Page), family), Path.GetDirectoryName(arguments.Page)!);
        }
        else
        {
            page.Source = arguments.Page;
        }
        Task finished = await Task.WhenAny(done.Task, Task.Delay(LoadTimeout));
        return finished == done.Task ? await done.Task : $"{arguments.Page}: not loaded within {LoadTimeout.TotalSeconds} s";
    }

    // reference.mjs's sheet: the font for every element and pseudo-element, and instant scrolling.
    internal static string WithFontSheet(string html, string family)
    {
        string sheet =
            $"<style>*, *::before, *::after, *::marker, *::placeholder {{ font-family: {family} !important; }}"
            + " * { scroll-behavior: auto !important; }</style>";
        Match head = HeadEnd().Match(html);
        return head.Success ? html.Insert(head.Index, sheet) : sheet + html;
    }

    [GeneratedRegex("</head\\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex HeadEnd();

    // Done when the page has not been busy (loading, decoding) for three checks in a row.
    private static async Task SettleAsync(WebView page)
    {
        var clock = Stopwatch.StartNew();
        int quiet = 0;
        while (quiet < 3)
        {
            if (clock.Elapsed > SettleTimeout)
                throw new InvalidOperationException($"the page was still busy after {SettleTimeout.TotalSeconds} s");
            await Task.Delay(SettleStep);
            quiet = page.IsBusy ? 0 : quiet + 1;
        }
    }

    private static byte[] Crop(byte[] bgra, int stride, int width, int height)
    {
        var cropped = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
            Array.Copy(bgra, y * stride * 4, cropped, y * width * 4, width * 4);
        return cropped;
    }
}

internal sealed class ViewerScreen : DarkraiseScreen
{
    public WebViewerView View { get; } = new();
}

internal sealed class ViewerRootView : ViewBase<ViewerScreen>
{
    protected override Control BuildView(ViewerScreen vm) => vm.View;
}
