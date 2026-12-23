using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.KnownHosts;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Benchmarks;

// The Remote module's side of the remote.* rows, over its public API: the units of work and the forced algorithms of
// tools/benchmarks/openssh_bench.py against the same server, which the one input, the connection file, describes.
internal static class RemoteRows
{
    public const string ConnectEd25519Id = "remote.connect-ed25519";
    public const string ConnectMlKemId = "remote.connect-mlkem";

    // A pass connects so many times, one after another: check the host key, log in, run true, disconnect.
    public static async Task<RowResult> ConnectAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        TextWriter stdout
    )
    {
        int connections = DriverRows.Option(options, "connections");
        SshKeyExchangeAlgorithm kex = KeyExchange(options);
        using JsonDocument file = ConnectionFile(inputs);
        SshConnectionInfo? last = null;
        TimedPasses timed = await BenchProtocol
            .TimeAsync(
                warmup,
                passes,
                null,
                async () =>
                {
                    for (int i = 0; i < connections; i++)
                    {
                        last = await ConnectOnceAsync(ConnectionOptions(file.RootElement, kex)).ConfigureAwait(false);
                    }
                }
            )
            .ConfigureAwait(false);
        return new RowResult(
            timed.PassesMs,
            Checksum(Encoding.ASCII.GetBytes(NegotiatedNames(last!))),
            null,
            (double)timed.AllocatedBytes / ((long)passes * connections)
        );
    }

    private static async Task<SshConnectionInfo> ConnectOnceAsync(SshConnectionOptions options)
    {
        SshConnection connection = await SshConnection.ConnectAsync(options).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            SshCommandResult result = await connection.RunCommandAsync("true").ConfigureAwait(false);
            if (result.Exit.ExitCode != 0)
            {
                throw new InvalidOperationException("the command true ended with " + result.Exit);
            }

            return connection.Info;
        }
    }

    // The key is given by its path because ssh, too, reads the file at each connect.
    private static SshConnectionOptions ConnectionOptions(JsonElement file, SshKeyExchangeAlgorithm kex) =>
        new(Text(file, "host"), Text(file, "user"))
        {
            Port = file.GetProperty("port").GetInt32(),
            HostKeyVerifier = new KnownHostsVerifier(new KnownHostsFile(Text(file, "knownHosts"))) { ReadOnlyFiles = [] },
            Authentication = [new SshPublicKeyAuthentication([Text(file, "keyFile")])],
            Algorithms = new SshAlgorithms
            {
                KeyExchanges = [kex],
                HostKeys = [SshSignatureAlgorithm.Ed25519],
                Ciphers = [SshCipherAlgorithm.Aes256Gcm],
            },
            KeepAliveInterval = TimeSpan.Zero,
        };

    private static string NegotiatedNames(SshConnectionInfo info) =>
        SshAlgorithms.NameOf(info.KeyExchange)
        + "\n"
        + SshAlgorithms.NameOf(info.HostKeyAlgorithm)
        + "\n"
        + SshAlgorithms.NameOf(info.CipherToClient)
        + "\n"
        + SshAlgorithms.NameOf(info.CipherToServer)
        + "\n";

    private static SshKeyExchangeAlgorithm KeyExchange(string options)
    {
        using JsonDocument document = JsonDocument.Parse(options);
        if (document.RootElement.TryGetProperty("kex", out JsonElement value) && value.ValueKind == JsonValueKind.String)
        {
            foreach (SshKeyExchangeAlgorithm algorithm in Enum.GetValues<SshKeyExchangeAlgorithm>())
            {
                if (value.ValueEquals(SshAlgorithms.NameOf(algorithm)))
                {
                    return algorithm;
                }
            }
        }

        throw new BenchUsageException("option kex must be the wire name of a key exchange method");
    }

    private static JsonDocument ConnectionFile(IReadOnlyList<byte[]> inputs)
    {
        if (inputs.Count != 1)
        {
            throw new BenchUsageException("a remote row takes one input, the connection file");
        }

        return DriverRows.Parse(inputs[0]);
    }

    private static string Text(JsonElement file, string name) => file.GetProperty(name).GetString()!;

    private static string Checksum(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content))[..16];
}
