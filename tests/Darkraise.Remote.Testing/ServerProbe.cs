using System.Globalization;
using System.Net.Sockets;
using System.Text;

namespace Darkraise.Remote.Testing;

/// <summary>
/// Reads an SSH server's identification line with no SSH client: enough to tell that the announced server is there and
/// which release it is. Scaffolding until the module's transport can connect (spec §3.4).
/// </summary>
public static class ServerProbe
{
    private const int MaximumReceived = 4096;
    private const int MaximumLine = 255;
    private const int Shown = 64;

    public static TimeSpan DefaultLimit { get; } = TimeSpan.FromSeconds(5);

    /// <summary>The first line the server sends that starts with <c>SSH-</c>, without its line end.</summary>
    /// <param name="server">The server to connect to.</param>
    /// <param name="limit">The bound on the whole exchange; <see cref="DefaultLimit"/> when null.</param>
    /// <param name="cancellationToken">Cancels the probe; it surfaces as <see cref="OperationCanceledException"/>.</param>
    /// <exception cref="ServerProbeException">
    /// The peer refused, closed early, stayed silent past the limit, sent a line longer than 255 bytes or 4,096 bytes
    /// without an identification, or identified itself with a protocol version other than 2.0.
    /// </exception>
    public static async Task<string> ReadIdentificationAsync(
        RemoteServer server,
        TimeSpan? limit = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(server);
        cancellationToken.ThrowIfCancellationRequested();
        TimeSpan bound = limit ?? DefaultLimit;
        using CancellationTokenSource limited = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limited.CancelAfter(bound);
        byte[] received = new byte[MaximumReceived];
        int count = 0;
        int lineStart = 0;
        try
        {
            using TcpClient client = new();
            await client.ConnectAsync(server.Endpoint.Host, server.Endpoint.Port, limited.Token).ConfigureAwait(false);
            NetworkStream stream = client.GetStream();
            while (true)
            {
                int end = Array.IndexOf(received, (byte)'\n', lineStart, count - lineStart);
                if (end >= 0)
                {
                    ReadOnlySpan<byte> line = received.AsSpan(lineStart, end + 1 - lineStart);
                    if (line.Length > MaximumLine)
                        throw Failure(server, "sent a line longer than 255 bytes", received, count);
                    if (line.StartsWith("SSH-"u8))
                    {
                        try
                        {
                            ParseLine(line);
                        }
                        catch (FormatException exception)
                        {
                            throw Failure(server, exception.Message, received, count);
                        }
                        return Encoding.ASCII.GetString(line).TrimEnd('\r', '\n');
                    }
                    lineStart = end + 1;
                    continue;
                }
                if (count - lineStart > MaximumLine)
                    throw Failure(server, "sent a line longer than 255 bytes", received, count);
                if (count == received.Length)
                    throw Failure(server, "sent 4096 bytes without an identification", received, count);
                int read = await stream.ReadAsync(received.AsMemory(count), limited.Token).ConfigureAwait(false);
                if (read == 0)
                    throw Failure(server, "closed the connection before an identification", received, count);
                count += read;
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw Failure(server, $"sent no identification within {bound.TotalMilliseconds:0} ms", received, count);
        }
        catch (SocketException exception)
        {
            throw Failure(server, $"refused the connection to {server.Endpoint}: {exception.Message}", received, count);
        }
        catch (IOException exception)
        {
            throw Failure(server, $"broke the connection: {exception.Message}", received, count);
        }
    }

    /// <summary>The protocol and software versions of an identification line, with or without its line end.</summary>
    /// <exception cref="FormatException">The line is empty, longer than 255 bytes, not <c>SSH-</c>, or not protocol 2.0.</exception>
    public static (string Protocol, string Software) ParseLine(ReadOnlySpan<byte> line)
    {
        if (line.IsEmpty)
            throw new FormatException("an empty line is not an identification");
        if (line.Length > MaximumLine)
            throw new FormatException($"a line of {line.Length.ToString(CultureInfo.InvariantCulture)} bytes is longer than 255");
        if (line[^1] == (byte)'\n')
            line = line[..^1];
        if (!line.IsEmpty && line[^1] == (byte)'\r')
            line = line[..^1];
        if (!line.StartsWith("SSH-"u8))
            throw new FormatException("the line does not start with SSH-");
        string text = Encoding.ASCII.GetString(line[4..]);
        int dash = text.IndexOf('-', StringComparison.Ordinal);
        if (dash <= 0)
            throw new FormatException("the line has no protocol version");
        string protocol = text[..dash];
        if (protocol != "2.0")
            throw new FormatException($"protocol {protocol} is not 2.0");
        string software = text[(dash + 1)..].Split(' ', 2)[0];
        if (software.Length == 0)
            throw new FormatException("the line has no software version");
        return (protocol, software);
    }

    /// <summary>
    /// Whether an identification line names the release the server's labels give: <c>OpenSSH_&lt;version&gt;</c>, with
    /// or without the release's own <c>p&lt;n&gt;</c>, or <c>dropbear_&lt;version&gt;</c>.
    /// </summary>
    public static bool Matches(RemoteServer server, string line)
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(line);
        string software;
        try
        {
            software = ParseLine(Encoding.ASCII.GetBytes(line)).Software;
        }
        catch (FormatException)
        {
            return false;
        }
        return server.Software switch
        {
            "openssh" => software == $"OpenSSH_{server.Version}"
                || software == $"OpenSSH_{WithoutPortableRelease(server.Version)}",
            "dropbear" => software == $"dropbear_{server.Version}",
            _ => false,
        };
    }

    // 8.9p1 -> 8.9; a version with no p<n> suffix is returned as it is.
    private static string WithoutPortableRelease(string version)
    {
        int p = version.LastIndexOf('p');
        return p > 0 && p < version.Length - 1 && version.AsSpan(p + 1).IndexOfAnyExceptInRange('0', '9') < 0
            ? version[..p]
            : version;
    }

    private static ServerProbeException Failure(RemoteServer server, string what, byte[] received, int count)
    {
        string arrived =
            count == 0
                ? "received nothing"
                : $"received {count.ToString(CultureInfo.InvariantCulture)} bytes: {Escape(received.AsSpan(0, Math.Min(count, Shown)))}";
        return new ServerProbeException($"{server.Id}: the peer {what}; {arrived}");
    }

    private static string Escape(ReadOnlySpan<byte> bytes)
    {
        StringBuilder text = new();
        foreach (byte value in bytes)
        {
            if (value is >= 0x20 and < 0x7F)
                text.Append((char)value);
            else
                text.Append(CultureInfo.InvariantCulture, $"\\x{value:X2}");
        }
        return text.ToString();
    }
}
