using System.Text;

namespace Darkraise.Dlender;

/// <summary>The entry point; a class of its own name, because a top-level program's is public and clashes where tests refer to two.</summary>
internal static class EntryPoint
{
    private static int Main(string[] args)
    {
        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, key) =>
        {
            key.Cancel = true;
            stop.Cancel();
        };
        using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false));
        return DlenderProgram.Run(args, output, stop.Token);
    }
}
