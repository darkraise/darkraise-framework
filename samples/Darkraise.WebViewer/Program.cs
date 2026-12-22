namespace Darkraise.Samples.WebViewer;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (WebViewerArguments.Parse(args, out string? error) is not { } arguments)
        {
            Console.Error.WriteLine($"darkraise-webview: {error}");
            Console.Error.WriteLine(WebViewerArguments.Usage);
            return 2;
        }
        if (arguments.CapturePath is null)
            Native.FreeOwnConsole();
        new ViewerApp(arguments).RunAot([]);
        return Environment.ExitCode;
    }
}
