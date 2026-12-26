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

    // Whether what starts a program stays its parent. Perl becomes the program.
    public static bool StaysParent => Timeout is not null;

    public string Path { get; }

    // Skips the test where the program is not installed, or nothing that ends it.
    public static LimitedProgram Require(string name, TimeSpan? limit = null)
    {
        string? path = Find(name);
        Assert.SkipWhen(path is null, $"{name} is not on PATH.");
        return Create(path, limit ?? Limit);
    }

    // The same for a program that no PATH leads to, such as sftp-server. It takes the first of the folders that has it.
    public static LimitedProgram RequireIn(string[] folders, string name)
    {
        string? path = Find(name, folders);
        Assert.SkipWhen(path is null, $"{name} is not in {string.Join(" or ", folders)}.");
        return Create(path, Limit);
    }

    // Runs it to its end. Behind the input there is no more, so nothing answers a question.
    public async Task<LimitedProgramResult> RunAsync(
        byte[] input,
        string[] arguments,
        params (string Name, string? Value)[] environment
    )
    {
        Process process = await StartWhenFreeAsync(arguments, environment);
        try
        {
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
            _ = LeaveAsync(process);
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
        Process process = await StartWhenFreeAsync(arguments, environment);
        try
        {
            process.StandardInput.Close();
            await test(process);
        }
        finally
        {
            try
            {
                await EndAsync(process);
            }
            finally
            {
                _ = LeaveAsync(process);
            }
        }
    }

    // Starts it in a folder, for a test that talks to it over its input and its output. That is for a program which ends by
    // itself at the end of its input, and so on Windows too.
    public async Task<RunningProgram> StartAsync(string folder, params string[] arguments) =>
        new(await StartWhenFreeAsync(arguments, [], folder), _limit + Reserve, ended: () => Room.Release());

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

    private static LimitedProgram Create(string path, TimeSpan limit)
    {
        Assert.SkipWhen(Timeout is null && Perl is null, "Neither timeout nor perl is on PATH to end a program that hangs.");
        return new LimitedProgram(path, limit);
    }

    // Waits for a place first. The program has it from then on, until it has ended and whatever the test does.
    private async Task<Process> StartWhenFreeAsync(
        string[] arguments,
        (string Name, string? Value)[] environment,
        string folder = ""
    )
    {
        await Room.WaitAsync(TestContext.Current.CancellationToken);
        try
        {
            return Start(arguments, environment, folder);
        }
        catch
        {
            Room.Release();
            throw;
        }
    }

    // The test is done with the program, which has ended by then, all but always. One that has not keeps its place until its
    // limit ends it, and nobody waits for that here.
    private static async Task LeaveAsync(Process process)
    {
        await process.WaitForExitAsync();
        Room.Release();
        process.Dispose();
    }

    private Process Start(string[] arguments, (string Name, string? Value)[] environment, string folder)
    {
        TakeStart(ref _started);
        // An alarm takes whole seconds, and 0 of them would be none at all.
        double limit = Timeout is null ? Math.Ceiling(_limit.TotalSeconds) : _limit.TotalSeconds;
        string seconds = limit.ToString(CultureInfo.InvariantCulture);
        ProcessStartInfo start = Timeout is not null
            ? new ProcessStartInfo(Timeout, ["-k", "2", seconds, Path, .. arguments])
            : new ProcessStartInfo(Perl!, ["-e", "alarm shift; exec { $ARGV[0] } @ARGV or die $!", seconds, Path, .. arguments]);
        start.WorkingDirectory = folder;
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
        string? passed = OperatingSystem.IsWindows() && name == "timeout" ? Environment.SystemDirectory : null;
        return Find(
            name,
            (Environment.GetEnvironmentVariable("PATH") ?? "")
                .Split(System.IO.Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
                .Where(folder => !string.Equals(folder.TrimEnd('\\'), passed, StringComparison.OrdinalIgnoreCase))
        );
    }

    private static string? Find(string name, IEnumerable<string> folders)
    {
        string file = OperatingSystem.IsWindows() ? $"{name}.exe" : name;
        return folders.Select(folder => System.IO.Path.Combine(folder, file)).FirstOrDefault(File.Exists);
    }
}

internal sealed record LimitedProgramResult(int ExitCode, byte[] Output, string Error)
{
    // All that it wrote.
    public string Text => Encoding.UTF8.GetString(Output) + Error;
}

// What LimitedProgram.StartAsync has started.
internal sealed class RunningProgram : IAsyncDisposable
{
    private readonly Process _process;
    private readonly TimeSpan _patience;

    public RunningProgram(Process process, TimeSpan patience, Action ended)
    {
        _process = process;
        _patience = patience;
        Input = process.StandardInput.BaseStream;
        Output = process.StandardOutput.BaseStream;
        Error = process.StandardError.ReadToEndAsync();
        Exit = EndAsync(process, ended);
    }

    // Its standard input. Closing it tells the program to end.
    public Stream Input { get; }

    // Its standard output.
    public Stream Output { get; }

    // All that it writes to its standard error, once it has ended.
    public Task<string> Error { get; }

    // Its exit code.
    public Task<int> Exit { get; }

    // Closes its input and waits for its end.
    public async ValueTask DisposeAsync()
    {
        try
        {
            await Input.DisposeAsync();
        }
        catch (IOException)
        {
            // It has ended already, and what was still to be written has nowhere to go.
        }

        await Exit.WaitAsync(_patience);
        _process.Dispose();
    }

    // `ended` frees the program's place, so nothing but its end may lead there.
    private static async Task<int> EndAsync(Process process, Action ended)
    {
        await process.WaitForExitAsync();
        ended();
        return process.ExitCode;
    }
}
