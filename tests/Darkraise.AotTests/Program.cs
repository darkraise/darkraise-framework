namespace Darkraise.AotTests;

internal static class Program
{
    private static int Main(string[] args) =>
        CheckHost.Run(args, CheckRegistry.All, Platform.Current(), Console.Out, Console.Error, () => DateTimeOffset.UtcNow);
}
