using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Darkraise.Benchmarks;

namespace Darkraise.Tests.Benchmarks;

// The managed side of each remote row, once and small, so that its first run is not the dispatch.
public sealed class RemoteRowsRunTests
{
    private const string Curve25519 = "curve25519-sha256";
    private const string AesGcm = """{"cipher":"aes256-gcm@openssh.com"}""";
    private const string ChaCha = """{"cipher":"chacha20-poly1305@openssh.com"}""";
    private const string Keys = """{"roundTrips":30}""";
    private const string Channels = """{"channels":4,"bytes":100000}""";

    // The row, its options, the connections it makes for two passes behind a warm-up, and what it checksums.
    public static TheoryData<string, string, int, string> Rows =>
        new()
        {
            { RemoteRows.ConnectEd25519Id, Connects(Curve25519), 6, Negotiated(Curve25519) },
            { RemoteRows.ConnectMlKemId, Connects("mlkem768x25519-sha256"), 6, Negotiated("mlkem768x25519-sha256") },
            { RemoteRows.DownloadAes256GcmId, AesGcm, 3, RemoteRowServer.DigestOf(RemoteRowServer.PayloadLength) },
            { RemoteRows.UploadAes256GcmId, AesGcm, 3, RemoteRowServer.DigestOf(RemoteRowServer.PayloadLength) },
            { RemoteRows.DownloadChaCha20Id, ChaCha, 3, RemoteRowServer.DigestOf(RemoteRowServer.PayloadLength) },
            { RemoteRows.UploadChaCha20Id, ChaCha, 3, RemoteRowServer.DigestOf(RemoteRowServer.PayloadLength) },
            { RemoteRows.KeystrokeId, Keys, 1, DigestOf("abcdefghijklmnopqrstuvwxyzabcd") },
            { RemoteRows.ChannelsId, Channels, 1, RemoteRowServer.DigestOf(100_000, times: 4) },
            { RemoteRows.RekeyCurve25519Id, Turns(Curve25519), 2, RemoteRowServer.DigestOf(1024 * 1024) },
            { RemoteRows.RekeyMlKemId, Turns("mlkem768x25519-sha256"), 2, RemoteRowServer.DigestOf(1024 * 1024) },
            { RemoteRows.RekeyNistP256Id, Turns("ecdh-sha2-nistp256"), 2, RemoteRowServer.DigestOf(1024 * 1024) },
        };

    [Theory(Timeout = 60_000)]
    [MemberData(nameof(Rows))]
    public async Task Each_row_runs_whole_at_a_small_size(string id, string options, int connections, string checksum)
    {
        await using var server = new RemoteRowServer();

        var (exit, output, error) = await RunAsync(
            id,
            options,
            server,
            warmup: 1,
            passes: 2,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(("", 0), (error, exit));
        using JsonDocument document = JsonDocument.Parse(output);
        JsonElement result = document.RootElement;
        Assert.Equal(id, result.GetProperty("row").GetString());
        Assert.Equal(checksum, result.GetProperty("checksum").GetString());
        Assert.Equal(2, result.GetProperty("passesMs").EnumerateArray().Count(ms => ms.GetDouble() > 0));
        Assert.True(result.GetProperty("allocBytesPerOp").GetDouble() > 0);
        Assert.InRange(result.GetProperty("cpuSecondsPerPass").GetDouble(), 0, 60);
        Assert.Equal(connections, server.Connections);
        Assert.Empty(server.Left);
    }

    [Theory(Timeout = 60_000)]
    [InlineData(RemoteRows.DownloadAes256GcmId, AesGcm, nameof(RowFault.WrongByte), "the file that arrived is not the payload")]
    [InlineData(RemoteRows.DownloadAes256GcmId, AesGcm, nameof(RowFault.ShortOutput), "the file that arrived is not the payload")]
    [InlineData(RemoteRows.DownloadAes256GcmId, AesGcm, nameof(RowFault.BadStatus), "SftpException: ")]
    [InlineData(RemoteRows.UploadAes256GcmId, AesGcm, nameof(RowFault.WrongByte), "the file that arrived is not the payload")]
    [InlineData(RemoteRows.UploadAes256GcmId, AesGcm, nameof(RowFault.ShortOutput), "the file that arrived is not the payload")]
    [InlineData(RemoteRows.UploadAes256GcmId, AesGcm, nameof(RowFault.BadStatus), "SftpException: ")]
    [InlineData(RemoteRows.KeystrokeId, Keys, nameof(RowFault.WrongByte), "byte 29 came back as another one, or not at all")]
    [InlineData(RemoteRows.KeystrokeId, Keys, nameof(RowFault.ShortOutput), "byte 29 came back as another one, or not at all")]
    [InlineData(RemoteRows.KeystrokeId, Keys, nameof(RowFault.BadStatus), "the command stty ")]
    [InlineData(RemoteRows.ChannelsId, Channels, nameof(RowFault.WrongByte), "a command gave something else than the payload")]
    [InlineData(RemoteRows.ChannelsId, Channels, nameof(RowFault.ShortOutput), "a command gave 99999 bytes and not 100000")]
    [InlineData(RemoteRows.ChannelsId, Channels, nameof(RowFault.BadStatus), "the command head -c ")]
    public async Task A_wrong_byte_a_short_output_and_a_bad_status_fail_the_row(
        string id,
        string options,
        string fault,
        string message
    )
    {
        await using var server = new RemoteRowServer { Fault = Enum.Parse<RowFault>(fault) };

        var (exit, output, error) = await RunAsync(
            id,
            options,
            server,
            warmup: 0,
            passes: 1,
            TestContext.Current.CancellationToken
        );

        Assert.Equal((1, ""), (exit, output));
        Assert.Contains(message, error, StringComparison.Ordinal);
        Assert.Empty(server.Left);
    }

    [Theory(Timeout = 60_000)]
    [InlineData(nameof(RowFault.WrongByte), "a turn gave something else than the payload")]
    [InlineData(nameof(RowFault.BadStatus), "the command while ")]
    public async Task A_rekey_row_fails_by_its_data_and_its_status_too(string fault, string message)
    {
        await using var server = new RemoteRowServer { Fault = Enum.Parse<RowFault>(fault) };

        var (exit, output, error) = await RunAsync(
            RemoteRows.RekeyCurve25519Id,
            Turns(Curve25519),
            server,
            warmup: 0,
            passes: 1,
            TestContext.Current.CancellationToken
        );

        Assert.Equal((1, ""), (exit, output));
        Assert.Contains(message, error, StringComparison.Ordinal);
    }

    // The rows of the theory above change their keys once a turn. With what the module changes them after by itself they never do.
    [Fact(Timeout = 60_000)]
    public async Task A_rekey_row_whose_keys_stay_fails()
    {
        await using var server = new RemoteRowServer();
        byte[] file = await File.ReadAllBytesAsync(server.ConnectionFile, TestContext.Current.CancellationToken);

        InvalidOperationException failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            RemoteRows.RekeyAsync([file], Turns(Curve25519), warmup: 0, passes: 1, rekeyAfterBytes: 1024 * 1024 * 1024)
        );

        Assert.Equal("0 key exchanges in a pass of 3 turns", failure.Message);
    }

    private static string Connects(string kex) => $$"""{"kex":"{{kex}}","connections":2}""";

    private static string Turns(string kex) => $$"""{"kex":"{{kex}}","turns":3,"turnBytes":1048576}""";

    private static string Negotiated(string kex) =>
        DigestOf(kex + "\nssh-ed25519\naes256-gcm@openssh.com\naes256-gcm@openssh.com\n");

    private static string DigestOf(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(text)))[..16];

    // A row blocks its thread until it is done, as the program's Main does.
    private static Task<(int Exit, string Output, string Error)> RunAsync(
        string id,
        string options,
        RemoteRowServer server,
        int warmup,
        int passes,
        CancellationToken cancellationToken
    ) =>
        Task.Run(
                () =>
                {
                    using var stdout = new StringWriter(CultureInfo.InvariantCulture);
                    using var stderr = new StringWriter(CultureInfo.InvariantCulture);
                    string[] counts = ["--warmup", $"{warmup}", "--passes", $"{passes}"];
                    int exit = BenchCommand.Run(
                        ["run", id, .. counts, "--options", options, server.ConnectionFile],
                        stdout,
                        stderr
                    );
                    return (exit, stdout.ToString().TrimEnd(), stderr.ToString().TrimEnd());
                },
                cancellationToken
            )
            .WaitAsync(cancellationToken);
}
