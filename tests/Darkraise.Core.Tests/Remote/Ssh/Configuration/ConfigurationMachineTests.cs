using System.Net;
using System.Security.AccessControl;
using System.Text;
using Darkraise.Remote.Ssh.Configuration;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Ssh.Configuration;

// What the evaluation takes from the machine that the test runs on, and which files it refuses to read there.
public sealed class ConfigurationMachineTests : IDisposable
{
    private const UnixFileMode Private = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private const UnixFileMode PrivateFolder = Private | UnixFileMode.UserExecute;

    private readonly ConfigurationFolder _folder = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void The_version_is_the_one_that_a_server_is_told()
    {
        Assert.Equal(SshIdentification.Client, "SSH-2.0-" + ConfigurationMachine.Current.SoftwareVersion);
    }

    [Fact]
    public void The_default_files_are_those_of_OpenSSH()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Assert.SkipWhen(home.Length == 0, "The user who runs the tests has no home directory.");
        Assert.Equal(Path.Combine(home, ".ssh", "config"), SshConfiguration.DefaultUserFile);
        Assert.Equal(
            OperatingSystem.IsWindows()
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ssh", "ssh_config")
                : "/etc/ssh/ssh_config",
            SshConfiguration.DefaultSystemFile
        );
    }

    [Fact]
    public async Task The_machine_tells_its_names_and_its_addresses()
    {
        ConfigurationMachine machine = ConfigurationMachine.Current;
        Assert.Equal(Environment.UserName, machine.LocalUser);
        Assert.Equal(Dns.GetHostName(), machine.LocalHost);
        Assert.Equal(OperatingSystem.IsWindows(), machine.IsWindows);
        Assert.Equal(OperatingSystem.IsLinux(), machine.UserId is not null);
        Assert.True(machine.UserId is not "" && (machine.UserId ?? "").All(char.IsAsciiDigit));

        Assert.Equal(Environment.GetEnvironmentVariable("PATH"), machine.Variable("PATH"));
        Assert.Null(machine.Variable("DARKRAISE_NO_SUCH_VARIABLE"));
        Assert.Contains(machine.VariableNames(), static name => name.Equals("PATH", StringComparison.OrdinalIgnoreCase));

        Assert.Contains(machine.LocalAddresses(null), IPAddress.IsLoopback);
        Assert.Empty(machine.LocalAddresses("no such interface"));

        Assert.NotNull(await machine.CanonicalName("localhost", Token));
        Assert.Null(await machine.CanonicalName(new string('a', 300), Token));
    }

    [Fact]
    public void A_path_is_read_by_the_rules_of_its_system()
    {
        ConfigurationMachine unix = new FakeMachine().Machine;
        ConfigurationMachine windows = unix with { IsWindows = true, Home = @"C:\Users\me" };
        (string Path, bool OnUnix, bool OnWindows)[] rows =
        [
            ("/a", true, true),
            (@"\a", false, true),
            (@"\\server\share", false, true),
            (@"C:\a", false, true),
            ("c:/a", false, true),
            ("C:a", false, false),
            ("C:", false, false),
            ("1:/a", false, false),
            ("a/b", false, false),
            (@"a\b", false, false),
            ("./a", false, false),
            ("", false, false),
        ];
        foreach ((string path, bool onUnix, bool onWindows) in rows)
        {
            Assert.Equal((path, onUnix, onWindows), (path, unix.IsAbsolute(path), windows.IsAbsolute(path)));
        }

        Assert.Equal("/home/alice/.ssh/config", unix.UserFile);
        Assert.Equal(@"C:\Users\me\.ssh\config", windows.UserFile);
        Assert.Null((unix with { Home = null }).UserFile);
        Assert.Equal("/a", unix.Join("/", "a"));
        Assert.Equal("a/b", windows.Join("a/", "b"));
        Assert.Equal("/a/", unix.DirectoryOf(@"/a/b\c"));
        Assert.Equal(@"/a/b\", windows.DirectoryOf(@"/a/b\c"));
        Assert.Equal("", unix.DirectoryOf("a"));
    }

    [Fact]
    public async Task What_is_no_file_opens_as_none()
    {
        ConfigurationMachine machine = _folder.Machine;
        string file = _folder.Write("text", "one", "a");
        _folder.Write("", "one", ".b");
        Stream? opened = machine.OpenFile(file, true);
        Assert.NotNull(opened);
        using (var reader = new StreamReader(opened, Encoding.UTF8))
        {
            Assert.Equal("text", await reader.ReadToEndAsync(Token));
        }

        Assert.Null(machine.OpenFile(_folder.PathOf("one", "c"), true));
        Assert.Null(machine.OpenFile(_folder.PathOf("two", "a"), true));
        Assert.Null(machine.OpenFile(_folder.PathOf("one"), true));
        Assert.Null(machine.OpenFile(Path.Combine(file, "a"), true));

        char separator = Path.DirectorySeparatorChar;
        Assert.Equal([".b", "a"], machine.ListDirectory(_folder.PathOf("one") + separator).Order(StringComparer.Ordinal));
        Assert.Empty(machine.ListDirectory(_folder.PathOf("two") + separator));
        Assert.Empty(machine.ListDirectory(file + separator));
    }

    [Fact]
    public async Task The_default_files_and_what_they_include_are_read_from_their_folders()
    {
        _folder.Write("Include conf.d/*\nPort 23", ".ssh", "config");
        _folder.Write("User bob\nIdentityFile ~/a", ".ssh", "conf.d", "1");
        _folder.Write("Include more", "etc", "ssh_config");
        _folder.Write("HashKnownHosts yes", "etc", "more");
        SshHostConfiguration read = await new SshConfiguration { Machine = _folder.Machine }.EvaluateAsync(
            new SshConfigurationQuery("web"),
            Token
        );
        Assert.Equal(["User bob", $"IdentityFile {_folder.FullPath}/a", "Port 23", "HashKnownHosts yes"], FakeMachine.Show(read));
    }

    // The place that a file is read in says whose it is, and not what stands at the end of a link there.
    [Fact]
    public async Task A_link_does_not_change_whose_a_file_is()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows does not let every user make a link.");
        string one = _folder.Write("Port 23", "etc", "one");
        string two = _folder.Write("User bob", ".ssh", "two");
        File.CreateSymbolicLink(_folder.PathOf(".ssh", "config"), one);
        File.CreateSymbolicLink(_folder.PathOf("etc", "ssh_config"), two);
        SshHostConfiguration read = await new SshConfiguration { Machine = _folder.Machine }.EvaluateAsync(
            new SshConfigurationQuery("web"),
            Token
        );
        Assert.Equal(["Port 23", "User bob"], FakeMachine.Show(read));
        Assert.Equal([true, false], read.Directives.Select(static directive => directive.IsFromUserFile).ToArray());
    }

    // Debian and Ubuntu write files as 0664, for a group that has the user in it alone. The folder tells whether it does.
    [Fact]
    public void A_right_to_write_counts_where_others_reach_the_file()
    {
        (int File, int Folder, bool IsWritable)[] rows =
        [
            (0b110_100_100, 0b111_101_101, false),
            (0b110_000_000, 0b111_000_000, false),
            (0b111_101_101, 0b111_111_111, false),
            (0b110_110_100, 0b111_000_000, false),
            (0b110_110_100, 0b111_110_110, false),
            (0b110_110_100, 0b111_111_101, true),
            (0b110_110_100, 0b111_101_101, true),
            (0b110_110_000, 0b111_001_000, true),
            (0b110_100_110, 0b111_000_000, true),
            (0b110_100_110, 0b111_101_101, true),
            (0b000_000_010, 0b111_000_000, true),
        ];
        foreach ((int file, int folder, bool isWritable) in rows)
        {
            Assert.Equal(
                (file, folder, isWritable),
                (file, folder, ConfigurationFileGuard.IsWritable((UnixFileMode)file, (UnixFileMode)folder))
            );
        }
    }

    [Fact]
    public async Task A_file_that_others_can_write_is_refused_on_Linux_and_macOS()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no permissions of this kind.");
        const UnixFileMode groupCanWrite = Private | UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.OtherRead;
        const UnixFileMode othersCanWrite = Private | UnixFileMode.GroupRead | UnixFileMode.OtherRead | UnixFileMode.OtherWrite;
        const UnixFileMode openFolder =
            PrivateFolder
            | UnixFileMode.GroupRead
            | UnixFileMode.GroupWrite
            | UnixFileMode.GroupExecute
            | UnixFileMode.OtherRead
            | UnixFileMode.OtherExecute;
        string config = _folder.Write("Port 23", ".ssh", "config");
        string folder = _folder.PathOf(".ssh");
        await RequireReadAsync(null);

        SetMode(config, groupCanWrite);
        await RequireReadAsync(null);
        SetMode(folder, openFolder);
        await RequireReadAsync(config);
        SetMode(config, othersCanWrite);
        await RequireReadAsync(config);
        SetMode(folder, PrivateFolder);
        await RequireReadAsync(config);

        // The folder of the file itself counts, not the one with the link to it.
        string target = _folder.Write("Port 23", "kept", "config");
        SetMode(target, groupCanWrite);
        File.Delete(config);
        File.CreateSymbolicLink(config, target);
        SetMode(folder, openFolder);
        await RequireReadAsync(null);
        SetMode(_folder.PathOf("kept"), openFolder);
        await RequireReadAsync(config);

        // One that the application names is its own business.
        SshHostConfiguration read = await new SshConfiguration(config).EvaluateAsync(new SshConfigurationQuery("web"), Token);
        Assert.Equal(23, read.Port);
    }

    [Fact]
    public async Task A_file_that_others_can_write_is_refused_on_Windows()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows keeps a list of rights with a file.");
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        string config = _folder.Write("Port 23", ".ssh", "config");
        await RequireReadAsync(null);
        ConfigurationFolder.Allow(config, FileSystemRights.ReadAndExecute);
        await RequireReadAsync(null);
        ConfigurationFolder.Allow(config, FileSystemRights.AppendData);
        await RequireReadAsync(config);

        // What it includes is held to the same.
        File.Delete(config);
        _folder.Write(@"Include ~\more", ".ssh", "config");
        string more = _folder.Write("Port 23", "more");
        await RequireReadAsync(null);
        ConfigurationFolder.Allow(more, FileSystemRights.ChangePermissions);
        await RequireReadAsync(more);

        SshHostConfiguration read = await new SshConfiguration(more).EvaluateAsync(new SshConfigurationQuery("web"), Token);
        Assert.Equal(23, read.Port);
    }

    // Reads the default files: the port they name, or the refusal of one of them.
    private async Task RequireReadAsync(string? refused)
    {
        var configuration = new SshConfiguration { Machine = _folder.Machine };
        var query = new SshConfigurationQuery("web");
        if (refused is null)
        {
            Assert.Equal(23, (await configuration.EvaluateAsync(query, Token)).Port);
            return;
        }

        SshConfigurationException error = await Assert.ThrowsAsync<SshConfigurationException>(() =>
            configuration.EvaluateAsync(query, Token)
        );
        Assert.StartsWith($"{refused}: ", error.Message, StringComparison.Ordinal);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Contains("chmod go-w", error.Message, StringComparison.Ordinal);
        }
    }

    private static void SetMode(string path, UnixFileMode mode)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, mode);
        }
    }
}
