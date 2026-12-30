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
        new BrowserApp().RunAot(places);
        return Environment.ExitCode;
    }
}
