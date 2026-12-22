using System.Text;

namespace Darkraise.Assets.Sweep;

internal static class Program
{
    static int Main(string[] args)
    {
        if (args is ["worker"])
        {
            var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            using var requests = new StreamReader(Console.OpenStandardInput(), utf8);
            using var replies = new StreamWriter(Console.OpenStandardOutput(), utf8);
            Worker.Run(requests, replies, Readers.For);
            return 0;
        }

        string self = Environment.ProcessPath ?? throw new InvalidOperationException("The tool's own path is unknown.");
        return Cli.Run(args, Console.Out, Console.Error, () => new WorkerProcess(self, ["worker"]));
    }
}
