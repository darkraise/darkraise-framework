using System.Diagnostics;
using Darkraise.Browser.Capture;

namespace Darkraise.Browser;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args is ["--capture-states", var folder])
        {
            using var capture = new CaptureApp(Path.GetFullPath(folder));
            capture.RunAot();
            return Environment.ExitCode;
        }
        // The browser that runs already has another working folder.
        string[] places = [.. args.Select(place => File.Exists(place) ? Path.GetFullPath(place) : place)];
        var browser = new BrowserApp();
        browser.RunAot(places);
        if (browser.Late.Count > 0 && Environment.ProcessPath is { } program)
            Process.Start(program, browser.Late)?.Dispose();
        return Environment.ExitCode;
    }
}
