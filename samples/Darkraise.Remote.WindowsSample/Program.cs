using Darkraise.Remote.Sample;
using Darkraise.Win32UI.Remote;

namespace Darkraise.Remote.WindowsSample;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        if (Command.Parse(args, new PageantConnector(), out string reason) is not { } command)
        {
            Console.Error.WriteLine($"{Command.Program}: {reason}");
            Console.Error.WriteLine(Command.Usage);
            return 2;
        }

        // It reads nothing before a command asks for it.
        var store = new WindowsSecretStore("Darkraise.Remote.WindowsSample");
        return await Attended.RunAsync((terminal, token) => command.RunAsync(terminal, UserFiles.Own, store, token));
    }
}
