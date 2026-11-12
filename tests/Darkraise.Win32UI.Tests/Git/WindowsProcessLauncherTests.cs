using System.ComponentModel;
using System.Diagnostics;
using System.Security;
using System.Text;
using Darkraise.Git.Execution;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Git;

namespace Darkraise.Win32UI.Tests.Git;

public sealed class WindowsProcessLauncherTests : IDisposable
{
    private const string Value = "with space \"quoted\" é";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "darkraise-git-tests", Guid.NewGuid().ToString("N"));
    private readonly string _git;

    public WindowsProcessLauncherTests()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "empty.gitconfig"), string.Empty);
        _git = (
            GitExecutable.ResolveAsync().GetAwaiter().GetResult()
            ?? throw new InvalidOperationException("git 2.43.1+ is required to run these tests.")
        ).Path;
    }

    // Outside any repository, with no user or system config, so only the arguments decide what git does.
    private ProcessStartInfo Info(params string[] arguments)
    {
        var info = new ProcessStartInfo(_git)
        {
            WorkingDirectory = _root,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments)
            info.ArgumentList.Add(argument);
        info.Environment["LC_ALL"] = "C.UTF-8";
        info.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        info.Environment["GIT_CONFIG_GLOBAL"] = Path.Combine(_root, "empty.gitconfig");
        info.Environment["GIT_CEILING_DIRECTORIES"] = Path.GetDirectoryName(_root)!;
        info.Environment["LAUNCHER_VALUE"] = Value;
        return info;
    }

    private sealed record Outcome(int ExitCode, string Output, string Error, bool InJob);

    private static async Task<Outcome> LaunchAsync(ProcessStartInfo info, byte[]? input = null)
    {
        using var job = new JobObject();
        var (process, standardInput, standardOutput, standardError) = WindowsProcessLauncher.Launch(
            info,
            job.Handle,
            WindowsProcessLauncher.ProcessStartLock.Value!
        );
        using (process)
        {
            Assert.True(NativeMethods.IsProcessInJob(process.Handle, job.Handle, out var inJob));
            var output = Task.Run(async () =>
            {
                using var reader = new StreamReader(standardOutput, Encoding.UTF8);
                return await reader.ReadToEndAsync();
            });
            var error = Task.Run(async () =>
            {
                using var reader = new StreamReader(standardError, Encoding.UTF8);
                return await reader.ReadToEndAsync();
            });
            if (input is not null)
                await standardInput.WriteAsync(input);
            await standardInput.DisposeAsync();
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
            return new Outcome(
                process.ExitCode,
                await output.WaitAsync(TimeSpan.FromSeconds(30)),
                await error.WaitAsync(TimeSpan.FromSeconds(30)),
                inJob
            );
        }
    }

    private static async Task<string> StartAsync(ProcessStartInfo info)
    {
        using var process = Process.Start(info)!;
        process.StandardInput.Close();
        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
        return output;
    }

    [Fact]
    public void The_process_start_lock_is_found()
    {
        Assert.NotNull(WindowsProcessLauncher.ProcessStartLock.Value);
    }

    [Fact]
    public async Task A_launched_process_is_in_its_job_from_the_start()
    {
        var outcome = await LaunchAsync(Info("--version"));

        Assert.True(outcome.InJob);
        Assert.Equal(0, outcome.ExitCode);
        Assert.StartsWith("git version", outcome.Output);
    }

    [Fact]
    public async Task Standard_input_error_environment_exit_code_and_directory_pass_through()
    {
        var hash = await LaunchAsync(Info("hash-object", "--stdin"), Encoding.UTF8.GetBytes("hello\n"));
        var mixed = await LaunchAsync(Info("-c", "alias.x=!printf 'é ü\\n' >&2; printf '%s' \"$LAUNCHER_VALUE\"; exit 3", "x"));
        var directory = await LaunchAsync(Info("rev-parse", "--show-prefix"));

        Assert.Equal("ce013625030ba8dba906f756967f9e9ca394464a", hash.Output.Trim());
        Assert.Equal("é ü", mixed.Error.Trim());
        Assert.Equal(Value, mixed.Output);
        Assert.Equal(3, mixed.ExitCode);
        Assert.Equal(128, directory.ExitCode);
        Assert.Contains("not a git repository", directory.Error);
    }

    [Fact]
    public async Task Arguments_reach_git_as_process_start_passes_them()
    {
        // git appends "$@" to a shell alias, so the trailing `:` swallows the copy.
        string[] arguments =
        [
            "-c",
            "alias.args=!printf '[%s]' \"$@\"; :",
            "args",
            "a b",
            "",
            "c\"d",
            "e\\",
            "f\\\"g",
            "tab\there",
        ];

        var launched = await LaunchAsync(Info(arguments));
        var started = await StartAsync(Info(arguments));

        Assert.Equal(started, launched.Output);
        Assert.Contains("[a b][]", launched.Output);
    }

    [Fact]
    public async Task Twenty_fast_exits_are_all_in_their_jobs()
    {
        for (var i = 0; i < 20; i++)
        {
            var outcome = await LaunchAsync(Info("--version"));
            Assert.True(outcome.InJob && outcome.ExitCode == 0, $"run {i}: in job {outcome.InJob}, exit {outcome.ExitCode}");
        }
    }

    [Fact]
    public void A_start_info_the_launcher_cannot_honour_is_refused()
    {
        var shell = Info("--version");
        shell.RedirectStandardError = false;
        using var job = new JobObject();

        Assert.Throws<ArgumentException>(() =>
            WindowsProcessLauncher.Launch(shell, job.Handle, WindowsProcessLauncher.ProcessStartLock.Value!)
        );
    }

    [Theory]
    [InlineData("UserName")]
    [InlineData("Domain")]
    [InlineData("Password")]
    [InlineData("PasswordInClearText")]
    [InlineData("LoadUserProfile")]
    public void A_start_info_naming_another_account_is_refused(string field)
    {
        var info = Info("--version");
        switch (field)
        {
            case "UserName":
                info.UserName = "someone";
                break;
            case "Domain":
                info.Domain = "WORKGROUP";
                break;
            case "Password":
                var password = new SecureString();
                password.AppendChar('x');
                info.Password = password;
                break;
            case "PasswordInClearText":
                info.PasswordInClearText = "secret";
                break;
            default:
                info.LoadUserProfile = true;
                break;
        }
        using var job = new JobObject();

        Assert.Throws<ArgumentException>(() =>
            WindowsProcessLauncher.Launch(info, job.Handle, WindowsProcessLauncher.ProcessStartLock.Value!)
        );
    }

    [Theory]
    [InlineData("UseShellExecute")]
    [InlineData("RedirectStandardInput")]
    [InlineData("RedirectStandardOutput")]
    [InlineData("Arguments")]
    public void Each_start_info_setting_the_launcher_cannot_honour_is_refused(string setting)
    {
        var info = Info("--version");
        switch (setting)
        {
            case "UseShellExecute":
                info.UseShellExecute = true;
                break;
            case "RedirectStandardInput":
                info.RedirectStandardInput = false;
                break;
            case "RedirectStandardOutput":
                info.RedirectStandardOutput = false;
                break;
            default:
                info.ArgumentList.Clear();
                info.Arguments = "--version";
                break;
        }
        using var job = new JobObject();

        Assert.Throws<ArgumentException>(() =>
            WindowsProcessLauncher.Launch(info, job.Handle, WindowsProcessLauncher.ProcessStartLock.Value!)
        );
    }

    [Fact]
    public void The_environment_block_is_sorted_without_case_and_leaves_out_null_values()
    {
        var block = WindowsProcessLauncher.EnvironmentBlock(
            new Dictionary<string, string?>
            {
                ["b"] = "2",
                ["A"] = "1",
                ["Gone"] = null,
                ["c"] = "3",
            }
        );
        var empty = WindowsProcessLauncher.EnvironmentBlock(new Dictionary<string, string?>());

        Assert.Equal("A=1\0b=2\0c=3\0\0\0", new string(block));
        Assert.Equal("\0\0", new string(empty));
    }

    [Fact]
    public async Task A_child_started_meanwhile_does_not_hold_a_launched_processs_output_open()
    {
        // Each child sleeps far longer than the bound below; a child that inherited a launch's output pipe would keep
        // that launch's output open, and reading it to its end would wait for the child.
        // Children keep starting for as long as the launches run (up to 200), so Process.Start overlaps every launch.
        var children = new List<Process>();
        var firstChild = new TaskCompletionSource();
        using var stop = new CancellationTokenSource();
        var starter = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                lock (children)
                {
                    if (children.Count >= 200)
                        break;
                }
                var child = Process.Start(Info("-c", "alias.wait=!sleep 60", "wait"))!;
                lock (children)
                    children.Add(child);
                firstChild.TrySetResult();
            }
        });
        try
        {
            await firstChild.Task.WaitAsync(TimeSpan.FromSeconds(30));
            var clock = Stopwatch.StartNew();
            for (var i = 0; i < 20; i++)
                Assert.Equal(0, (await LaunchAsync(Info("--version"))).ExitCode);

            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(30), $"20 launches took {clock.Elapsed}");
        }
        finally
        {
            stop.Cancel();
            await starter;
            lock (children)
            {
                foreach (var child in children)
                {
                    try
                    {
                        child.Kill(entireProcessTree: true);
                    }
                    catch (Exception exception) when (exception is InvalidOperationException or Win32Exception) { }
                    child.Dispose();
                }
            }
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }
}
