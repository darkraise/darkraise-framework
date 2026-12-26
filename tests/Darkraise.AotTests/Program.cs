namespace Darkraise.AotTests;

internal static class Program
{
    private static int Main(string[] args) =>
        args is [Modules.LoggingChecks.CrashArgument, var place, var folder]
            ? Modules.LoggingChecks.Crash(place, folder)
            : CheckHost.Run(args, CheckRegistry.All, Platform.Current(), Console.Out, Console.Error, () => DateTimeOffset.UtcNow);
}
