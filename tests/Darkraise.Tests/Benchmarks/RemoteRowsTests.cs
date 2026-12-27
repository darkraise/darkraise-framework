using System.Globalization;
using System.Text.Json;
using Darkraise.Benchmarks;

namespace Darkraise.Tests.Benchmarks;

public sealed class RemoteRowsTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"darkraise-bench-ssh-{Guid.NewGuid():N}.json");

    public RemoteRowsTests() => File.WriteAllText(_file, "no JSON");

    public void Dispose() => File.Delete(_file);

    [Theory]
    [InlineData("remote.connect-ed25519")]
    [InlineData("remote.connect-mlkem")]
    [InlineData("remote.sftp-download-aes256gcm")]
    [InlineData("remote.sftp-upload-aes256gcm")]
    [InlineData("remote.sftp-download-chacha20")]
    [InlineData("remote.sftp-upload-chacha20")]
    [InlineData("remote.keystroke")]
    [InlineData("remote.channels")]
    [InlineData("remote.rekey-curve25519")]
    [InlineData("remote.rekey-mlkem")]
    [InlineData("remote.rekey-nistp256")]
    public void Each_row_is_registered_and_takes_the_options_of_the_table(string id)
    {
        BenchRow row = Assert.Single(BenchCommand.DefaultRows, r => r.Id == id);
        Assert.True(row.TakesOptions);
        Assert.NotNull(row.RunAsync);

        // The connection file is the last thing a row looks at, so this message says that the options passed.
        var (exit, error) = Run(id, TableOptions(id));

        Assert.Equal(2, exit);
        Assert.Equal("the connection file is not JSON", error);
    }

    [Theory]
    [InlineData("remote.connect-ed25519", """{"kex":"curve25519-sha256"}""", "option connections must be a positive integer")]
    [InlineData(
        "remote.connect-ed25519",
        """{"kex":"curve25519-sha256","connections":0}""",
        "option connections must be a positive integer"
    )]
    [InlineData(
        "remote.connect-ed25519",
        """{"kex":"curve25519-sha256","connections":1.5}""",
        "option connections must be a positive integer"
    )]
    [InlineData("remote.connect-ed25519", """{"connections":1}""", "option kex must be the wire name of a key exchange method")]
    [InlineData(
        "remote.connect-ed25519",
        """{"kex":5,"connections":1}""",
        "option kex must be the wire name of a key exchange method"
    )]
    [InlineData(
        "remote.connect-ed25519",
        """{"kex":"Curve25519Sha256","connections":1}""",
        "option kex must be the wire name of a key exchange method"
    )]
    [InlineData(
        "remote.connect-ed25519",
        """{"kex":"diffie-hellman-group1-sha1","connections":1}""",
        "option kex must be the wire name of a key exchange method"
    )]
    [InlineData("remote.sftp-download-aes256gcm", "{}", "option cipher must be the wire name of a cipher")]
    [InlineData("remote.sftp-download-aes256gcm", """{"cipher":1}""", "option cipher must be the wire name of a cipher")]
    [InlineData(
        "remote.sftp-download-aes256gcm",
        """{"cipher":"Aes256Gcm"}""",
        "option cipher must be the wire name of a cipher"
    )]
    [InlineData("remote.sftp-upload-aes256gcm", """{"cipher":"3des-cbc"}""", "option cipher must be the wire name of a cipher")]
    [InlineData("remote.keystroke", "{}", "option roundTrips must be a positive integer")]
    [InlineData("remote.keystroke", """{"roundTrips":-1}""", "option roundTrips must be a positive integer")]
    [InlineData("remote.channels", """{"bytes":1}""", "option channels must be a positive integer")]
    [InlineData("remote.channels", """{"channels":1,"bytes":0}""", "option bytes must be a positive integer")]
    [InlineData(
        "remote.rekey-mlkem",
        """{"kex":"mlkem768x25519-sha256","turnBytes":1}""",
        "option turns must be a positive integer"
    )]
    [InlineData(
        "remote.rekey-mlkem",
        """{"kex":"mlkem768x25519-sha256","turns":1}""",
        "option turnBytes must be a positive integer"
    )]
    [InlineData(
        "remote.rekey-mlkem",
        """{"turns":1,"turnBytes":1}""",
        "option kex must be the wire name of a key exchange method"
    )]
    public void A_wrong_option_is_named_before_the_connection_file_is_read(string id, string options, string message)
    {
        var (exit, error) = Run(id, options);

        Assert.Equal(2, exit);
        Assert.Equal(message, error);
    }

    [Fact]
    public void More_than_one_input_is_refused()
    {
        var (exit, error) = Run("remote.connect-ed25519", TableOptions("remote.connect-ed25519"), _file);

        Assert.Equal(2, exit);
        Assert.Equal("a remote row takes one input, the connection file", error);
    }

    private (int Exit, string Error) Run(string id, string options, params string[] more)
    {
        using var stdout = new StringWriter(CultureInfo.InvariantCulture);
        using var stderr = new StringWriter(CultureInfo.InvariantCulture);
        int exit = BenchCommand.Run(
            ["run", id, "--warmup", "0", "--passes", "1", "--options", options, _file, .. more],
            stdout,
            stderr
        );
        Assert.Equal("", stdout.ToString());
        return (exit, stderr.ToString().TrimEnd());
    }

    private static string TableOptions(string id)
    {
        string? root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "src", "Darkraise", "Darkraise.csproj")))
        {
            root = Path.GetDirectoryName(root);
        }

        Assert.NotNull(root);
        using JsonDocument table = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(root, "tests", "Darkraise.Benchmarks", "rows.json"))
        );
        JsonElement row = table
            .RootElement.GetProperty("rows")
            .EnumerateArray()
            .Single(r => r.GetProperty("id").GetString() == id);
        return row.GetProperty("options").GetRawText();
    }
}
