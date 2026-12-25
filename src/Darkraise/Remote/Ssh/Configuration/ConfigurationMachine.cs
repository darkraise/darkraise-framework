using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Darkraise.Remote.Ssh.Configuration;

// All that the evaluation of a configuration takes from the machine it runs on. Tests and the fuzz target pass their own, which
// may be one of another system: paths are put together by its rules and not by those of the system the test runs on.
[Experimental("DRREMOTE001")]
internal sealed record ConfigurationMachine
{
    private const string ProcessStatus = "/proc/self/status";

    // Made anew each time, for the variables and the user may have changed. It opens no configuration file.
    public static ConfigurationMachine Current => Create();

    // %d and `~`. Null where the user has no home directory.
    public required string? Home { get; init; }

    // The directory of the system's ssh_config.
    public required string SystemDirectory { get; init; }

    // %u
    public required string LocalUser { get; init; }

    // %l, and up to its first dot %L.
    public required string LocalHost { get; init; }

    // %i. Null where there is none, or none that .NET can read.
    public required string? UserId { get; init; }

    public required bool IsWindows { get; init; }

    // What `Match version` compares.
    public required string SoftwareVersion { get; init; }

    // The value of an environment variable, null when it is not set.
    public required Func<string, string?> Variable { get; init; }

    public required Func<IReadOnlyList<string>> VariableNames { get; init; }

    // Opens the file at a path, null when there is none. True asks for the check of ConfigurationFileGuard, which every file but
    // one that the application named goes through. What cannot be opened throws as the file system does.
    public required Func<string, bool, Stream?> OpenFile { get; init; }

    // The names in the directory at a path, which ends in a separator. None when it does not exist.
    public required Func<string, IReadOnlyList<string>> ListDirectory { get; init; }

    // The addresses of every interface that is up, or of the one that is named, none when there is no such interface.
    public required Func<string?, IReadOnlyList<IPAddress>> LocalAddresses { get; init; }

    // The name that a host's name is an alias of, or the name itself, and null when it does not resolve. A final dot in the
    // question keeps the system's list of suffixes out of the answer.
    public required Func<string, CancellationToken, Task<string?>> CanonicalName { get; init; }

    private char Separator => IsWindows ? '\\' : '/';

    // The file of the user, null without a home directory.
    public string? UserFile => UserDirectory is null ? null : Join(UserDirectory, "config");

    // Where a relative Include of the user's file starts, null without a home directory.
    public string? UserDirectory => Home is null ? null : Join(Home, ".ssh");

    public string SystemFile => Join(SystemDirectory, "ssh_config");

    public bool IsSeparator(char c) => c == '/' || (IsWindows && c == '\\');

    // A path of Windows starts at a drive or a share. One that starts with a single separator is on the current drive, as it is
    // to every program there.
    public bool IsAbsolute(string path) =>
        path.Length > 0
        && (
            IsSeparator(path[0])
            || (IsWindows && path.Length > 2 && char.IsAsciiLetter(path[0]) && path[1] == ':' && IsSeparator(path[2]))
        );

    public string Join(string directory, string name) =>
        directory.Length > 0 && IsSeparator(directory[^1]) ? directory + name : directory + Separator + name;

    // The directory of a file, up to its separator.
    public string DirectoryOf(string file) =>
        file[..((IsWindows ? file.AsSpan().LastIndexOfAny('/', '\\') : file.LastIndexOf('/')) + 1)];

    // Waits for work that the token may not end: the lookup of a name once getaddrinfo runs, and the opening of a pipe or of a
    // file on a server that is gone. The work runs on then, and what it ends with is nobody's concern any more.
    public static async Task<T> WaitAsync<T>(Task<T> work, CancellationToken cancellationToken)
    {
        try
        {
            return await work.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _ = work.ContinueWith(
                static abandoned => _ = abandoned.Exception,
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default
            );
            throw;
        }
    }

    private static ConfigurationMachine Create()
    {
        string home = FolderOf(Environment.SpecialFolder.UserProfile);
        return new ConfigurationMachine
        {
            Home = Path.IsPathFullyQualified(home) ? home : null,
            SystemDirectory = OperatingSystem.IsWindows()
                ? Path.Combine(FolderOf(Environment.SpecialFolder.CommonApplicationData), "ssh")
                : "/etc/ssh",
            LocalUser = Environment.UserName,
            LocalHost = Dns.GetHostName(),
            UserId = OperatingSystem.IsLinux() ? ReadUserId() : null,
            IsWindows = OperatingSystem.IsWindows(),
            SoftwareVersion = $"Darkraise_{typeof(ConfigurationMachine).Assembly.GetName().Version?.ToString(3) ?? "0"}",
            Variable = Environment.GetEnvironmentVariable,
            VariableNames = static () => [.. Environment.GetEnvironmentVariables().Keys.Cast<string>()],
            OpenFile = ConfigurationFileGuard.Open,
            ListDirectory = NamesIn,
            LocalAddresses = AddressesOf,
            CanonicalName = LookUpAsync,
        };
    }

    private static string FolderOf(Environment.SpecialFolder folder) =>
        Environment.GetFolderPath(folder, Environment.SpecialFolderOption.DoNotVerify);

    // The first number of the line `Uid:` is the user's own id, as getuid gives it.
    private static string? ReadUserId()
    {
        try
        {
            return File.ReadLines(ProcessStatus)
                .Where(static line => line.StartsWith("Uid:", StringComparison.Ordinal))
                .Select(static line => line["Uid:".Length..].Trim().Split('\t')[0])
                .FirstOrDefault(static id => uint.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out _));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string[] NamesIn(string directory)
    {
        try
        {
            return [.. Directory.EnumerateFileSystemEntries(directory).Select(static entry => Path.GetFileName(entry))];
        }
        catch (DirectoryNotFoundException)
        {
            return [];
        }
        catch (IOException) when (!Directory.Exists(directory))
        {
            // A file has this path, whose name a pattern matched in the directory above.
            return [];
        }
    }

    // Linux does not know the state of many interfaces that are up: the loopback and those of tunnels.
    private static IPAddress[] AddressesOf(string? name) =>
        [
            .. NetworkInterface
                .GetAllNetworkInterfaces()
                .Where(static one => one.OperationalStatus is OperationalStatus.Up or OperationalStatus.Unknown)
                .Where(one => name is null || one.Name == name)
                .SelectMany(static one => one.GetIPProperties().UnicastAddresses)
                .Select(static address => address.Address),
        ];

    // The system's resolver follows the aliases of a name and tells where they end.
    private static async Task<string?> LookUpAsync(string name, CancellationToken cancellationToken)
    {
        try
        {
            Task<IPHostEntry> lookup = Dns.GetHostEntryAsync(name, cancellationToken);
            return (await WaitAsync(lookup, cancellationToken).ConfigureAwait(false)).HostName;
        }
        catch (Exception error) when (error is SocketException or ArgumentException)
        {
            return null;
        }
    }
}
