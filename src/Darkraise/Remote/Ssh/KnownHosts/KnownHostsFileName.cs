using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace Darkraise.Remote.Ssh.KnownHosts;

// A name that known_hosts lists a host under: `host` for port 22 and `[host]:port` for any other port, an address in its
// canonical form, ASCII letters lowered. To OpenSSH a name is bytes, and a `?` in a pattern stands for one of them, so Text
// has one character for each byte that the name has in UTF-8.
[Experimental("DRREMOTE001")]
internal sealed class KnownHostsFileName
{
    // The length of the random bytes that a hashed name is hidden under, and of the hash.
    public const int SaltSize = HMACSHA1.HashSizeInBytes;

    private const int DefaultPort = 22;

    private readonly byte[] _bytes;

    private KnownHostsFileName(string name)
    {
        Text = Lower(Encoding.UTF8.GetBytes(name));
        _bytes = Encoding.Latin1.GetBytes(Text);
    }

    public string Text { get; }

    public static KnownHostsFileName Of(RemoteEndpoint endpoint) =>
        endpoint.Port == DefaultPort
            ? WithoutPort(endpoint)
            : new(string.Create(CultureInfo.InvariantCulture, $"[{HostOf(endpoint)}]:{endpoint.Port}"));

    // The name the host has on port 22, whatever the port of the endpoint is.
    public static KnownHostsFileName WithoutPort(RemoteEndpoint endpoint) => new(HostOf(endpoint));

    // One character for each byte, ASCII letters lowered.
    public static string Lower(ReadOnlySpan<byte> text) =>
        string.Create(
            text.Length,
            text,
            static (lowered, bytes) =>
            {
                for (int i = 0; i < lowered.Length; i++)
                {
                    char c = (char)bytes[i];
                    lowered[i] = char.IsAsciiLetterUpper(c) ? (char)(c | 0x20) : c;
                }
            }
        );

    // The hashed form: `|1|salt|hash`, the last two in base64. The hash is HMAC-SHA1 of the name with the salt as its key.
    public string Hashed(ReadOnlySpan<byte> salt)
    {
        Span<byte> hash = stackalloc byte[SaltSize];
        Hash(salt, hash);
        return $"|1|{Convert.ToBase64String(salt)}|{Convert.ToBase64String(hash)}";
    }

    // Whether a host list that starts with '|' is this name in its hashed form.
    public bool IsHashedIn(ReadOnlySpan<byte> hosts)
    {
        ReadOnlySpan<byte> magic = "|1|"u8;
        if (!hosts.StartsWith(magic))
        {
            return false;
        }

        ReadOnlySpan<byte> fields = hosts[magic.Length..];
        int bar = fields.IndexOf((byte)'|');
        Span<byte> salt = stackalloc byte[SaltSize];
        Span<byte> hash = stackalloc byte[SaltSize];
        if (bar < 0 || !TryDecode(fields[..bar], salt) || !TryDecode(fields[(bar + 1)..], hash))
        {
            return false;
        }

        Span<byte> own = stackalloc byte[SaltSize];
        Hash(salt, own);
        return own.SequenceEqual(hash);
    }

    // The zone of an address stays as the application wrote it. .NET makes a number of an interface's name, which may be another
    // one when the system has started again, and none at all of a name that this system does not know.
    private static string HostOf(RemoteEndpoint endpoint)
    {
        if (endpoint.Address is not { } address)
        {
            return endpoint.Host;
        }

        int zone = endpoint.Host.IndexOf('%');
        string text = TextOf(address, OperatingSystem.IsWindows());
        return zone < 0 ? text : text + endpoint.Host[zone..].TrimEnd(']');
    }

    // An address without its zone, as OpenSSH writes it, which has the system do it. Every system writes the last four bytes of
    // ::192.0.2.1 and ::ffff:192.0.2.1 as an IPv4 address. Windows does so for two other forms too, ::ffff:0:192.0.2.1 and that
    // of ISATAP (RFC 5214), which ends in 0:5efe:192.0.2.1, and .NET does what Windows does, wherever it runs.
    internal static string TextOf(IPAddress address, bool isWindows)
    {
        byte[] bytes = address.GetAddressBytes();
        string text = new IPAddress(bytes).ToString();
        if (
            isWindows
            || bytes.Length == 4
            || !text.Contains('.')
            || address.IsIPv4MappedToIPv6
            || !bytes.AsSpan(0, 12).ContainsAnyExcept((byte)0)
        )
        {
            return text;
        }

        string start = text[..(text.LastIndexOf(':') + 1)];
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{start}{BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(12)):x}:{BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(14)):x}"
        );
    }

    private static bool TryDecode(ReadOnlySpan<byte> text, Span<byte> value) =>
        Base64.DecodeFromUtf8(text, value, out int read, out int written) == OperationStatus.Done
        && read == text.Length
        && written == value.Length;

    private void Hash(ReadOnlySpan<byte> salt, Span<byte> hash)
    {
#pragma warning disable CA5350 // the file format's definition is HMAC-SHA1, and what it hides is a name, not a secret
        HMACSHA1.HashData(salt, _bytes, hash);
#pragma warning restore CA5350
    }
}
