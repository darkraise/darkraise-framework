namespace Darkraise.Browser;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // The browser that runs already has another working folder.
        string[] places = [.. args.Select(place => File.Exists(place) ? Path.GetFullPath(place) : place)];
        new BrowserApp().RunAot(places);
        return Environment.ExitCode;
    }
}
