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
    [InlineData("""{"kex":"curve25519-sha256"}""", "option connections must be a positive integer")]
    [InlineData("""{"kex":"curve25519-sha256","connections":0}""", "option connections must be a positive integer")]
    [InlineData("""{"kex":"curve25519-sha256","connections":1.5}""", "option connections must be a positive integer")]
    [InlineData("""{"connections":1}""", "option kex must be the wire name of a key exchange method")]
    [InlineData("""{"kex":5,"connections":1}""", "option kex must be the wire name of a key exchange method")]
    [InlineData("""{"kex":"Curve25519Sha256","connections":1}""", "option kex must be the wire name of a key exchange method")]
    [InlineData(
        """{"kex":"diffie-hellman-group14-sha256","connections":1}""",
        "option kex must be the wire name of a key exchange method"
    )]
    public void A_wrong_option_is_named_before_the_connection_file_is_read(string options, string message)
    {
        var (exit, error) = Run("remote.connect-ed25519", options);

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
