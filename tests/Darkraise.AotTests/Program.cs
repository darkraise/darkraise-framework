namespace Darkraise.AotTests;

internal static class Program
{
    private static int Main(string[] args)
    {
        Console.Out.Write(Platform.Current().Describe(0) + "\n");
        return 0;
    }
}
