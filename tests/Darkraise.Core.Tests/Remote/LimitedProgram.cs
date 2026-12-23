using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Darkraise.Tests.Remote;

// An installed program, such as ssh-keygen, that a test runs. It is never left behind: `timeout` starts it and ends it at its
// limit, or, where there is no `timeout`, an alarm that perl sets before it becomes the program. So it ends also when the test
// hangs or its process is gone. A loop that goes wrong cannot fill the machine either: one test process runs at most MostAtOnce
// of them at a time and starts at most MostInAll.
internal sealed class LimitedProgram
{
    private const int MostAtOnce = 4;
    internal const int MostInAll = 400;

    // The programs take a fraction of a second.
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    // `timeout` kills a program that does not heed it after two more seconds.
    private static readonly TimeSpan Reserve = TimeSpan.FromSeconds(10);

    private static readonly SemaphoreSlim Room = new(MostAtOnce);
    private static readonly string? Timeout = Find("timeout");

    // The alarm holds only where a process can become another program. On Windows it would start one and end.
    private static readonly string? Perl = OperatingSystem.IsWindows() ? null : Find("perl");

    private static int _started;

    private readonly TimeSpan _limit;

    private LimitedProgram(string path, TimeSpan limit)
    {
        Path = path;
        _limit = limit;
    }

    public string Path { get; }

    // Skips the test where the program is not installed, or nothing that ends it.
    public static LimitedProgram Require(string name, TimeSpan? limit = null)
    {
        string? path = Find(name);
        Assert.SkipWhen(path is null, $"{name} is not on PATH.");
        Assert.SkipWhen(Timeout is null && Perl is null, "Neither timeout nor perl is on PATH to end a program that hangs.");
        return new LimitedProgram(path, limit ?? Limit);
    }

    // Runs it to its end. Behind the input there is no more, so nothing answers a question.
    public async Task<LimitedProgramResult> RunAsync(
        byte[] input,
        string[] arguments,
        params (string Name, string? Value)[] environment
    )
    {
        await Room.WaitAsync(TestContext.Current.CancellationToken);
        try
        {
            using Process process = Start(arguments, environment);
            using var output = new MemoryStream();
            Task reading = process.StandardOutput.BaseStream.CopyToAsync(output);
            Task<string> error = process.StandardError.ReadToEndAsync();
            try
            {
                await process.StandardInput.BaseStream.WriteAsync(input);
                process.StandardInput.Close();
            }
            catch (IOException)
            {
                // It has ended before it read all of its input, and what it wrote says why.
            }

            await Task.WhenAll(reading, error, process.WaitForExitAsync()).WaitAsync(_limit + Reserve);
            return new LimitedProgramResult(process.ExitCode, output.ToArray(), await error);
        }
        finally
        {
            Room.Release();
        }
    }

    // Runs it beside the test and ends it with the test. Not for Windows: there Git's `timeout` does not stay the parent of what
    // it has started, so the program would go on to its limit.
    public async Task RunBesideAsync(
        string[] arguments,
        Func<Process, Task> test,
        params (string Name, string? Value)[] environment
    )
    {
        await Room.WaitAsync(TestContext.Current.CancellationToken);
        try
        {
            using Process process = Start(arguments, environment);
            process.StandardInput.Close();
            try
            {
                await test(process);
            }
            finally
            {
                await EndAsync(process);
            }
        }
        finally
        {
            Room.Release();
        }
    }

    public static async Task EndAsync(Process process)
    {
        if (!process.HasExited)
        {
            process.Kill(entireProcessTree: true);
        }

        await process.WaitForExitAsync().WaitAsync(Reserve);
    }

    // Takes one of the starts that a test process has. The count stands still at the end, however long a loop goes on.
    internal static void TakeStart(ref int started)
    {
        if (Volatile.Read(ref started) >= MostInAll || Interlocked.Increment(ref started) > MostInAll)
        {
            throw new InvalidOperationException($"The tests want to start more than {MostInAll} programs. One of them loops.");
        }
    }

    private Process Start(string[] arguments, (string Name, string? Value)[] environment)
    {
        TakeStart(ref _started);
        // An alarm takes whole seconds, and 0 of them would be none at all.
        double limit = Timeout is null ? Math.Ceiling(_limit.TotalSeconds) : _limit.TotalSeconds;
        string seconds = limit.ToString(CultureInfo.InvariantCulture);
        ProcessStartInfo start = Timeout is not null
            ? new ProcessStartInfo(Timeout, ["-k", "2", seconds, Path, .. arguments])
            : new ProcessStartInfo(Perl!, ["-e", "alarm shift; exec { $ARGV[0] } @ARGV or die $!", seconds, Path, .. arguments]);
        start.UseShellExecute = false;
        start.CreateNoWindow = true;
        start.RedirectStandardInput = true;
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;

        // The agent of the user who runs the tests is never asked, and Git's `timeout` leaves the arguments as they are.
        start.Environment.Remove("SSH_AUTH_SOCK");
        start.Environment["MSYS2_ARG_CONV_EXCL"] = "*";
        foreach ((string name, string? value) in environment)
        {
            start.Environment[name] = value;
        }

        return Process.Start(start)!;
    }

    // The timeout.exe of Windows itself only waits.
    private static string? Find(string name)
    {
        string file = OperatingSystem.IsWindows() ? $"{name}.exe" : name;
        string? passed = OperatingSystem.IsWindows() && name == "timeout" ? Environment.SystemDirectory : null;
        return (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(System.IO.Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(folder => !string.Equals(folder.TrimEnd('\\'), passed, StringComparison.OrdinalIgnoreCase))
            .Select(folder => System.IO.Path.Combine(folder, file))
            .FirstOrDefault(File.Exists);
    }
}

internal sealed record LimitedProgramResult(int ExitCode, byte[] Output, string Error)
{
    // All that it wrote.
    public string Text => Encoding.UTF8.GetString(Output) + Error;
}
