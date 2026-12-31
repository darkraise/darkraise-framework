using Darkraise.Logging;

namespace Darkraise.Inference.Cli;

internal static class Program
{
    private const string Usage = "usage: darklm COMMAND [ARGUMENT]...";

    private static int Main(string[] args)
    {
        CrashLog.Install();
        if (args is ["--help"])
        {
            Console.Out.WriteLine(Usage);
            return 0;
        }

        if (args is [var command, ..])
            Console.Error.WriteLine($"darklm: there is no command '{command}'");
        Console.Error.WriteLine(Usage);
        return 2;
    }
}
