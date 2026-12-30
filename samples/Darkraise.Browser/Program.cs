namespace Darkraise.Browser;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        new BrowserApp().RunAot(args);
        return Environment.ExitCode;
    }
}
