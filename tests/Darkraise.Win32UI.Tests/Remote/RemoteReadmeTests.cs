using System.ComponentModel;
using Darkraise.Remote;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Win32UI.Remote;

namespace Darkraise.Win32UI.Tests.Remote;

// The samples of the README's sections on the Remote module's Windows half. Each is the text between the two markers of a test
// here, line for line.
public sealed class RemoteReadmeTests
{
    private const int Limit = 60_000;

    [Theory]
    [InlineData("Serial ports", "serial-port")]
    [InlineData("Pageant", "pageant")]
    [InlineData("Secret storage", "secret-store")]
    public void The_sample_of_a_section_is_the_body_of_its_test(string heading, string marker)
    {
        string root = RepositoryRoot();
        string[] readme = File.ReadAllLines(Path.Combine(root, "src", "Darkraise.Win32UI", "README.md"));
        int start = Array.IndexOf(readme, "## " + heading);
        Assert.True(start >= 0, $"The README has no section '{heading}'.");
        int next = Array.FindIndex(readme, start + 1, line => line.StartsWith("## ", StringComparison.Ordinal));
        string[] section = readme[start..(next < 0 ? readme.Length : next)];

        // One block, so that none stands there without a test.
        Assert.Equal(["```csharp", "```"], section.Where(line => line.StartsWith("```", StringComparison.Ordinal)));
        string[] sample = section[(Array.IndexOf(section, "```csharp") + 1)..Array.IndexOf(section, "```")];
        Assert.NotEmpty(sample);
        Assert.Equal(BodyOf(root, marker), sample);
    }

    [Fact(Timeout = Limit)]
    public async Task A_serial_port_is_read_until_its_adapter_is_pulled_out()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        // No port has this name, so nothing is sent to a device of this computer whatever becomes of the seam.
        const string portName = "darkraise-no-port";
        var device = new FakeSerialDevice();
        SerialTerminalOptions? opened = null;
        SerialTerminal.OpenDeviceForTest.Value = copy =>
        {
            opened = copy;
            return device;
        };
        device.Receive("login: "u8.ToArray());
        using var output = new Screen(device);
        List<string> warnings = [];

        // README:serial-port
        var options = new SerialTerminalOptions(portName) { BaudRate = 115_200 };
        await using SerialTerminal terminal = await SerialTerminal.OpenAsync(options, cancellationToken);
        try
        {
            // Many a console shows its prompt only when a key is pressed.
            await terminal.WriteAsync("\r"u8.ToArray(), cancellationToken);
            byte[] buffer = new byte[4096];
            while (true)
            {
                int read = await terminal.ReadAsync(buffer, cancellationToken);
                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            }
        }
        catch (RemoteConnectionException e)
        {
            // The adapter was pulled out. Once it is back, the same name opens a new terminal.
            ShowWarning(e.Message);
        }
        // README:end

        Assert.Equal(portName, opened!.PortName);
        Assert.Equal(115_200, opened.BaudRate);
        Assert.Equal("\r"u8.ToArray(), device.Sent);
        Assert.Equal("login: "u8.ToArray(), output.ToArray());
        Assert.Contains(portName, Assert.Single(warnings), StringComparison.Ordinal);

        void ShowWarning(string text) => warnings.Add(text);
    }

    // It makes the options and does not connect, so it asks no agent of the user who runs it.
    [Fact]
    public void A_login_can_use_both_agents_of_windows()
    {
        var options = new SshConnectionOptions("build.example", "deploy");

        // README:pageant
        options.Authentication =
        [
            // The agent of OpenSSH, which comes with Windows, and then Pageant. One that does not run is passed over.
            new SshAgentAuthentication(),
            new SshAgentAuthentication(new PageantConnector()),
        ];
        // README:end

        Assert.Equal(2, options.Authentication.Count);
        Assert.All(options.Authentication, method => Assert.IsType<SshAgentAuthentication>(method));
    }

    [Fact(Timeout = Limit)]
    public async Task A_passphrase_is_kept_listed_read_and_removed()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        var vault = new FakeCredentialVault();
        var store = new WindowsSecretStore("Example", vault);
        using RemoteSecret passphrase = RemoteSecret.FromText("correct horse");
        List<string> shown = [];

        // README:secret-store
        await store.SetAsync("id_ed25519", passphrase, cancellationToken);

        foreach (string name in await store.GetNamesAsync(cancellationToken))
        {
            // Another program of the user may have written this one.
            ShowEntry(RemoteText.Escape(name));
        }

        // Null when the entry is gone, for the user can remove it at any time. Then ask for the passphrase again.
        using RemoteSecret? kept = await store.GetAsync("id_ed25519", cancellationToken);

        bool isRemoved = await store.RemoveAsync("id_ed25519", cancellationToken);
        // README:end

        Assert.Equal(["id_ed25519"], shown);
        Assert.Equal("correct horse"u8.ToArray(), kept!.Span.ToArray());
        Assert.True(isRemoved);
        Assert.Null(vault.Find("Example/id_ed25519"));

        void ShowEntry(string name) => shown.Add(name);
    }

    // The lines between the two markers, without the indentation of the first one.
    private static string[] BodyOf(string root, string marker)
    {
        string[] source = File.ReadAllLines(
            Path.Combine(root, "tests", "Darkraise.Win32UI.Tests", "Remote", "RemoteReadmeTests.cs")
        );
        int start = Array.FindIndex(source, line => line.Trim() == "// README:" + marker);
        Assert.True(start >= 0, $"No test has the marker '{marker}'.");
        int end = Array.FindIndex(source, start, line => line.Trim() == "// README:end");
        Assert.True(end > start, $"The body of '{marker}' has no end.");
        string indentation = source[start][..source[start].IndexOf('/', StringComparison.Ordinal)];
        return
        [
            .. source[(start + 1)..end]
                .Select(line => line.StartsWith(indentation, StringComparison.Ordinal) ? line[indentation.Length..] : line),
        ];
    }

    // The program stands below the repository, or was started from it.
    private static string RepositoryRoot()
    {
        string[] starts = [AppContext.BaseDirectory, Environment.CurrentDirectory];
        foreach (string start in starts)
        {
            for (var folder = new DirectoryInfo(start); folder is not null; folder = folder.Parent)
            {
                if (File.Exists(Path.Combine(folder.FullName, "Darkraise Framework.slnx")))
                {
                    return folder.FullName;
                }
            }
        }

        throw new InvalidOperationException("The repository is neither above the program nor above the current folder.");
    }

    // What the application shows. The adapter is pulled out as soon as something is there, by which time the write is done.
    private sealed class Screen(FakeSerialDevice device) : MemoryStream
    {
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Write(buffer.Span);
            // Windows' number for a device that does not work.
            device.FailRead(new Win32Exception(31));
            return ValueTask.CompletedTask;
        }
    }
}
