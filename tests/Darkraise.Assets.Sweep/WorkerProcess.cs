using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Darkraise.Assets.Sweep;

/// <summary>A worker in a child process, spoken to over its standard input and output.</summary>
internal sealed class WorkerProcess : IWorkerChannel
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly Process _process;
    private Task<string?>? _reading;

    public WorkerProcess(string executable, IReadOnlyList<string> arguments)
    {
        var start = new ProcessStartInfo(executable)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            StandardInputEncoding = Utf8,
            StandardOutputEncoding = Utf8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        _process = Process.Start(start) ?? throw new InvalidOperationException($"'{executable}' did not start.");
    }

    public int ProcessId => _process.Id;

    public void Send(string request)
    {
        try
        {
            _process.StandardInput.Write(request);
            _process.StandardInput.Write('\n');
            _process.StandardInput.Flush();
        }
        catch (IOException)
        {
            // The process is gone and its pipe closed: the receive that follows reports the exit.
        }
    }

    public ReceiveStatus Receive(TimeSpan timeout, out string text)
    {
        _reading = _process.StandardOutput.ReadLineAsync();
        if (!_reading.Wait(timeout))
        {
            text = "";
            return ReceiveStatus.TimedOut;
        }

        if (_reading.Result is { } line)
        {
            text = line;
            return ReceiveStatus.Line;
        }

        // A process that closed its output may still be running; whoever asked ends it by disposing this. The id lets
        // a crash be matched to what the operating system logged about it.
        text = _process.WaitForExit(timeout)
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"exit code {_process.ExitCode} (0x{_process.ExitCode:X}), process {_process.Id}"
            )
            : "closed its output without exiting";
        return ReceiveStatus.Exited;
    }

    public void Dispose()
    {
        _process.Kill(entireProcessTree: true);
        _process.WaitForExit();
        // A read left waiting by a timeout ends now that the pipe is closed; its outcome is of no interest.
        _reading?.ContinueWith(static read => read.Exception, TaskScheduler.Default).Wait();
        _process.Dispose();
    }
}
