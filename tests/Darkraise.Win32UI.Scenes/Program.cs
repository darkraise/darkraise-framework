namespace Darkraise.Win32UI.Scenes;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args) =>
        Run(
            args,
            Console.Out,
            Console.Error,
            _ =>
            {
                Console.Error.WriteLine("no window host yet");
                return 1;
            }
        );

    internal static int Run(string[] args, TextWriter output, TextWriter error, Func<RunnerArguments, int> start)
    {
        if (!RunnerArguments.TryParse(args, SceneCatalog.Ids, out var arguments, out var message))
        {
            error.WriteLine(message);
            return 2;
        }

        if (arguments.List)
        {
            foreach (string id in SceneCatalog.Ids)
                output.WriteLine(id);
            return 0;
        }

        return start(arguments);
    }
}
