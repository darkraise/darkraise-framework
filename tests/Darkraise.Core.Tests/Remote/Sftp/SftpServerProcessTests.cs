using Darkraise.Remote;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Sftp;

// The steps that SftpHabitsTests takes with the scripted server, taken with OpenSSH's own where one is installed. So the scripted
// one cannot drift away from what a server does. Its two tests are a class each, so that they run side by side: they are the
// longest of the module.
public sealed class SftpServerProcessTests : SftpServerProcessSteps
{
    [Fact(Timeout = 60_000)]
    public Task Every_step_holds_with_an_installed_server() => TakeStepsAsync([]);
}

public sealed class SftpServerProcessWithoutExtensionsTests : SftpServerProcessSteps
{
    // The short names of its extensions, as `sftp-server -Q requests` lists them.
    private const string Extensions =
        "posix-rename,statvfs,fstatvfs,hardlink,fsync,lsetstat,limits,expand-path,copy-data,home-directory,users-groups-by-id";

    // A server that is denied its extensions does not announce them, which makes it one from before there were any.
    [Fact(Timeout = 60_000)]
    public Task Every_step_holds_with_an_installed_server_without_extensions() =>
        TakeStepsAsync(["-P", Extensions], SftpExtensions.None);
}

public abstract class SftpServerProcessSteps : IAsyncDisposable
{
    private static readonly SftpSessionSettings Settings = new(
        Endpoint: null,
        ServerIdentification: "SSH-2.0-OpenSSH",
        RemoteLimits.Default,
        Logger: null,
        TimeProvider.System
    );

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("darkraise-sftp-");
    private readonly List<RunningProgram> _servers = [];

    public async ValueTask DisposeAsync()
    {
        foreach (RunningProgram server in _servers)
        {
            await server.DisposeAsync();
        }

        // The steps may leave something read-only. Windows does not delete it, and Unix nothing that lies in such a folder.
        var withoutLinks = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
        };
        foreach (FileSystemInfo entry in _folder.EnumerateFileSystemInfos("*", withoutLinks))
        {
            entry.Attributes &= ~FileAttributes.ReadOnly;
        }

        _folder.Delete(recursive: true);
        GC.SuppressFinalize(this);
    }

    private protected async Task TakeStepsAsync(string[] arguments, SftpExtensions? announced = null)
    {
        // The server starts in the test's folder, so what it sees as "remote" is there.
        _folder.CreateSubdirectory("remote");
        string local = _folder.CreateSubdirectory("local").FullName;
        var steps = new SftpSteps(Start(arguments), Settings, "remote", local)
        {
            KeepsPermissions = !OperatingSystem.IsWindows(),
            KeepsLinks = !OperatingSystem.IsWindows(),
            Announced = announced,
        };

        await steps.RunAsync(TestContext.Current.CancellationToken);

        foreach (RunningProgram server in _servers)
        {
            await server.DisposeAsync();
            Assert.True(await server.Exit == 0, $"sftp-server ended with {await server.Exit}: {await server.Error}");
        }
    }

    // Starts a server for each session. With -e it writes what it has to say to its standard error and not to the machine's log.
    private Func<IRemoteByteSink, CancellationToken, Task<ISftpLink>> Start(string[] arguments)
    {
        LimitedProgram program = LimitedProgram.RequireIn(Folders(), "sftp-server");
        return async (sink, _) =>
        {
            RunningProgram server = await program.StartAsync(_folder.FullName, ["-e", .. arguments]);
            _servers.Add(server);
            return new SftpStreamLink(sink, server.Input, server.Output, EndAsync(server));
        };
    }

    // Where it lies on Debian and Ubuntu and on macOS. Git for Windows has it two folders beside its `timeout`.
    private static string[] Folders()
    {
        if (!OperatingSystem.IsWindows())
        {
            return ["/usr/lib/openssh", "/usr/libexec"];
        }

        string tools = Path.GetDirectoryName(LimitedProgram.Require("timeout").Path)!;
        return [Path.GetFullPath(Path.Combine(tools, "..", "lib", "ssh"))];
    }

    private static async Task<TerminalExit> EndAsync(RunningProgram server) => new(await server.Exit);
}
