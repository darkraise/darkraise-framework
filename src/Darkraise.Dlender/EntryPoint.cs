using System.Text;

namespace Darkraise.Dlender;

/// <summary>The entry point; a class of its own name, because a top-level program's is public and clashes where tests refer to two.</summary>
internal static class EntryPoint
{
    private static int Main(string[] args)
    {
        // An error on another thread reaches no one but this.
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            CrashFile.Write(e.ExceptionObject, CrashFile.UsualFolder);
            Environment.Exit(CrashFile.ExitCode);
        };
        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, key) =>
        {
            key.Cancel = true;
            stop.Cancel();
        };
        using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false));
        // Seen while the work goes on, and so never held back.
        using var progress = new StreamWriter(Console.OpenStandardError(), new UTF8Encoding(false)) { AutoFlush = true };
        return CrashFile.Guard(() => DlenderProgram.Run(args, output, progress, stop.Token), CrashFile.UsualFolder);
    }
}
