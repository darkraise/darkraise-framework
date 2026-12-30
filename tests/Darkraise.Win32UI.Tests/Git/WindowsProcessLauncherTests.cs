using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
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
    private ProcessStartInfo Info(params string[] arguments) => StartInfo(_git, _root, arguments);

    internal static ProcessStartInfo StartInfo(string git, string root, params string[] arguments)
    {
        var info = new ProcessStartInfo(git)
        {
            WorkingDirectory = root,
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
        info.Environment["GIT_CONFIG_GLOBAL"] = Path.Combine(root, "empty.gitconfig");
        info.Environment["GIT_CEILING_DIRECTORIES"] = Path.GetDirectoryName(root)!;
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
    public void Default_pipe_names_differ_and_end_in_a_guid()
    {
        var first = WindowsProcessLauncher.DefaultPipeName();
        var second = WindowsProcessLauncher.DefaultPipeName();

        Assert.NotEqual(first, second);
        Assert.Matches("-[0-9a-f]{32}$", first);
        Assert.Matches("-[0-9a-f]{32}$", second);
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
        using var password = new SecureString();
        switch (field)
        {
            case "UserName":
                info.UserName = "someone";
                break;
            case "Domain":
                info.Domain = "WORKGROUP";
                break;
            case "Password":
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
        // Each child reads its standard input until the test closes it at the end; a child that inherited a launch's
        // output pipe would keep that launch's output open, and reading it to its end would wait for the child.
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
                var child = Process.Start(Info("hash-object", "--stdin"))!;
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
            try
            {
                await starter;
            }
            finally
            {
                EndAll(children);
            }

            // Every child runs in the folder that Dispose deletes, so they all end here first. An output ends when the
            // last process that writes to it has: the git, and the shell and the sleep below it.
            using var bound = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            foreach (var child in children)
            {
                await child.StandardOutput.ReadToEndAsync(bound.Token);
                await child.WaitForExitAsync(bound.Token);
                child.Dispose();
            }
        }
    }

    // A child runs in the test's folder, which Windows does not delete while any process of the child's tree is alive. A
    // killed tree is still ending when Kill returns, and a process born during the kill is missed; a git whose input
    // ends exits by itself, after the processes it started.
    private static void EndAll(List<Process> children)
    {
        foreach (var child in children)
            child.StandardInput.Close();
        var clock = Stopwatch.StartNew();
        var late = 0;
        foreach (var child in children)
        {
            var left = TimeSpan.FromSeconds(30) - clock.Elapsed;
            if (!child.WaitForExit(left > TimeSpan.Zero ? left : TimeSpan.Zero))
            {
                late++;
                child.Kill(entireProcessTree: true);
            }
            child.Dispose();
        }
        Assert.Equal(0, late);
    }

    [Fact]
    public async Task A1_every_standard_stream_of_a_launched_git_is_an_async_file_stream()
    {
        using var job = new JobObject();
        var (process, standardInput, standardOutput, standardError) = WindowsProcessLauncher.Launch(
            Info("--version"),
            job.Handle,
            WindowsProcessLauncher.ProcessStartLock.Value!
        );
        using (process)
        {
            try
            {
                foreach (var stream in new[] { standardInput, standardOutput, standardError })
                    Assert.True(Assert.IsType<FileStream>(stream).IsAsync);
            }
            finally
            {
                await CloseAsync(process, standardInput, standardOutput, standardError);
            }
        }
    }

    [Fact]
    public async Task A3_a_second_client_cannot_open_a_launched_gits_pipe()
    {
        var prefix = $@"\\.\pipe\darkraise-git-test-{Guid.NewGuid():N}";
        var names = new List<string>();

        var missing = NativeMethods.CreateFileW(
            $"{prefix}-missing",
            NativeMethods.GENERIC_WRITE,
            0,
            0,
            NativeMethods.OPEN_EXISTING,
            0,
            0
        );
        Assert.Equal(NativeMethods.INVALID_HANDLE_VALUE, missing);
        Assert.Equal(NativeMethods.ERROR_FILE_NOT_FOUND, Marshal.GetLastPInvokeError());
        var server = CreateServer($"{prefix}-control");
        try
        {
            var client = NativeMethods.CreateFileW(
                $"{prefix}-control",
                NativeMethods.GENERIC_WRITE,
                0,
                0,
                NativeMethods.OPEN_EXISTING,
                0,
                0
            );
            Assert.NotEqual(NativeMethods.INVALID_HANDLE_VALUE, client);
            _ = NativeMethods.CloseHandle(client);
        }
        finally
        {
            _ = NativeMethods.CloseHandle(server);
        }

        using var job = new JobObject();
        var (process, standardInput, standardOutput, standardError) = WindowsProcessLauncher.Launch(
            Info("hash-object", "--stdin"),
            job.Handle,
            WindowsProcessLauncher.ProcessStartLock.Value!,
            () =>
            {
                var name = $"{prefix}-{names.Count}";
                names.Add(name);
                return name;
            }
        );
        using (process)
        {
            try
            {
                Assert.Equal(3, names.Count);
                uint[] access = [NativeMethods.GENERIC_READ, NativeMethods.GENERIC_WRITE, NativeMethods.GENERIC_WRITE];
                for (var index = 0; index < names.Count; index++)
                {
                    var intruder = NativeMethods.CreateFileW(
                        names[index],
                        access[index],
                        0,
                        0,
                        NativeMethods.OPEN_EXISTING,
                        0,
                        0
                    );
                    var lastError = Marshal.GetLastPInvokeError();
                    if (intruder != NativeMethods.INVALID_HANDLE_VALUE)
                        _ = NativeMethods.CloseHandle(intruder);
                    Assert.Equal(NativeMethods.INVALID_HANDLE_VALUE, intruder);
                    Assert.Equal(NativeMethods.ERROR_PIPE_BUSY, lastError);
                }
            }
            finally
            {
                await CloseAsync(process, standardInput, standardOutput, standardError);
            }
            Assert.Equal(0, process.ExitCode);
        }
    }

    internal static nint CreateServer(string name)
    {
        var server = NativeMethods.CreateNamedPipeW(
            name,
            NativeMethods.PIPE_ACCESS_INBOUND | NativeMethods.FILE_FLAG_FIRST_PIPE_INSTANCE,
            NativeMethods.PIPE_TYPE_BYTE | NativeMethods.PIPE_REJECT_REMOTE_CLIENTS,
            1,
            65536,
            65536,
            0,
            0
        );
        Assert.NotEqual(NativeMethods.INVALID_HANDLE_VALUE, server);
        return server;
    }

    // Closes stdin, drains both outputs and waits for exit, so the test leaves no git running.
    internal static async Task CloseAsync(Process process, Stream standardInput, Stream standardOutput, Stream standardError)
    {
        await standardInput.DisposeAsync();
        var output = new StreamReader(standardOutput).ReadToEndAsync();
        var error = new StreamReader(standardError).ReadToEndAsync();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
        await Task.WhenAll(output, error).WaitAsync(TimeSpan.FromSeconds(30));
        await standardOutput.DisposeAsync();
        await standardError.DisposeAsync();
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }
}

[CollectionDefinition("GitProcessHandles", DisableParallelization = true)]
public sealed class GitProcessHandlesCollectionDefinition;

[Collection("GitProcessHandles")]
public sealed class WindowsProcessLauncherHandleTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "darkraise-git-tests", Guid.NewGuid().ToString("N"));
    private readonly string _git;

    public WindowsProcessLauncherHandleTests()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "empty.gitconfig"), string.Empty);
        _git = (
            GitExecutable.ResolveAsync().GetAwaiter().GetResult()
            ?? throw new InvalidOperationException("git 2.43.1+ is required to run these tests.")
        ).Path;
    }

    [Fact]
    public async Task A31_a_pipe_that_cannot_be_created_throws_and_leaks_nothing()
    {
        var startLock = WindowsProcessLauncher.ProcessStartLock.Value!;
        using (var warmUpJob = new JobObject())
        {
            var (process, standardInput, standardOutput, standardError) = WindowsProcessLauncher.Launch(
                WindowsProcessLauncherTests.StartInfo(_git, _root, "--version"),
                warmUpJob.Handle,
                startLock
            );
            using (process)
                await WindowsProcessLauncherTests.CloseAsync(process, standardInput, standardOutput, standardError);
        }

        // Repeated, so a launcher that leaks even one handle per failed launch clears the margin left for other threads.
        const int launches = 10;
        var prefix = $@"\\.\pipe\darkraise-git-test-{Guid.NewGuid():N}";
        var squatters = Enumerable
            .Range(0, launches)
            .Select(launch => WindowsProcessLauncherTests.CreateServer($"{prefix}-{launch}-2"))
            .ToArray();
        try
        {
            using var job = new JobObject();
            int before;
            using (var self = Process.GetCurrentProcess())
                before = self.HandleCount;

            for (var launch = 0; launch < launches; launch++)
            {
                var next = 0;
                string[] names = [$"{prefix}-{launch}-1", $"{prefix}-{launch}-2", $"{prefix}-{launch}-3"];
                Assert.Throws<Win32Exception>(() =>
                    WindowsProcessLauncher.Launch(
                        WindowsProcessLauncherTests.StartInfo(_git, _root, "--version"),
                        job.Handle,
                        startLock,
                        () => names[next++]
                    )
                );
            }

            var accounting = new JOBOBJECT_BASIC_ACCOUNTING_INFORMATION();
            Assert.True(
                NativeMethods.QueryInformationJobObject(
                    job.Handle,
                    NativeMethods.JobObjectBasicAccountingInformation,
                    ref accounting,
                    (uint)Marshal.SizeOf<JOBOBJECT_BASIC_ACCOUNTING_INFORMATION>(),
                    out _
                )
            );
            Assert.Equal(0u, accounting.TotalProcesses);
            var after = int.MaxValue;
            for (var attempt = 0; attempt < 3; attempt++)
            {
                using (var self = Process.GetCurrentProcess())
                    after = self.HandleCount;
                if (after <= before + 2)
                    break;
                await Task.Delay(100);
            }
            Assert.True(after <= before + 2, $"handles before {before}, after {launches} failed launches {after}");
        }
        finally
        {
            foreach (var squatter in squatters)
                _ = NativeMethods.CloseHandle(squatter);
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }
}
