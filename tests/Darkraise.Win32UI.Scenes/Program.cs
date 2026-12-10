using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Scenes;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args) => Run(args, Console.Out, Console.Error, Start);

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

    private static int Start(RunnerArguments arguments)
    {
        var header = new ReportHeader(
            ReportHeader.CurrentBuild(),
            arguments.Machine,
            arguments.Commit,
            ClientWidth: 0,
            ClientHeight: 0,
            Scale: 0,
            Environment.OSVersion.VersionString,
            Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER") ?? "",
            Environment.ProcessorCount,
            Environment.GetEnvironmentVariable("DRUI_SOFTWARE_RENDER") is "1" or "true"
        );
        if (Environment.GetEnvironmentVariable("DARKRAISE_SCENES_HEADER_ONLY") == "1")
        {
            ReportTable.WriteHeader(Console.Out, header, withWindow: false);
            return 0;
        }

        AnimationClock.Pin();
        MotionSettings.Override = true;
        new ScenesApp(arguments, header).RunAot([]);
        return Environment.ExitCode;
    }
}
