using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Darkraise.Remote;

/// <summary>
/// Caps on what a peer or a file may ask of this side. The module holds every number it reads from one against its cap
/// before it sizes a buffer or does work for it.
/// </summary>
/// <remarks>
/// <para>
/// A server or a proxy that passes a cap ends its connection with a <see cref="RemoteProtocolException"/>. A key file, a
/// <c>known_hosts</c> file, an SSH agent or the configuration files of SSH that pass one make the call that reads them fail,
/// with the exception that this call documents, and one channel too many fails its opening alone. The message names the
/// member. More data than a window allows ends the connection too, and there the message names the channel.
/// </para>
/// <para>
/// A value is from 1 to 1,073,741,824 (1 GiB), but for <see cref="MaxTotalWindow"/> and <see cref="MaxKeyDerivationWork"/>,
/// which go up to 1 TiB, <see cref="MaxPacketLength"/>, which starts at 35,000, <see cref="MaxSftpMessageLength"/>, which
/// starts at 34,000, and <see cref="MaxSubnegotiationLength"/>, which starts at 64. An initializer given anything else throws
/// <see cref="ArgumentOutOfRangeException"/>. A default that OpenSSH has too says so.
/// </para>
/// <para>
/// The members about channels have to fit together, which an SSH connection checks before it connects:
/// <see cref="MaxChannelPacketLength"/> is at most <see cref="InitialChannelWindow"/> and at most
/// <see cref="MaxPacketLength"/> less 1,024, <see cref="InitialChannelWindow"/> is at most <see cref="MaxChannelWindow"/>, and
/// <see cref="MaxTotalWindow"/> is at least <see cref="MaxChannels"/> times <see cref="MaxChannelPacketLength"/>.
/// </para>
/// <para>
/// An SFTP server never ends the connection with what it passes. With <see cref="MaxSftpMessageLength"/> it ends the SFTP
/// client, and with <see cref="MaxDirectoryEntries"/> or <see cref="MaxDirectoryBytes"/> the one call that reads the directory.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed record RemoteLimits
{
    private const int Largest = 1024 * 1024 * 1024;
    private const long LargestLong = 1024L * Largest;

    // draft-ietf-secsh-filexfer-02 section 3: every server takes messages of this length.
    internal const int SmallestSftpMessageLength = 34_000;

    // RFC 4253 section 6.1: every implementation takes packets of this length.
    private const int SmallestPacketLength = 35_000;

    // Room for whatever a common server asks in one piece, the names of a few variables included.
    private const int SmallestSubnegotiationLength = 64;

    /// <summary>The limits that hold where none are given: every member at its default.</summary>
    public static RemoteLimits Default { get; } = new();

    /// <summary>
    /// The longest identification line in bytes, its line end included. Default 255, the most that RFC 4253 section 4.2
    /// allows.
    /// </summary>
    public int MaxIdentificationLength
    {
        get;
        init => field = Checked(value);
    } = 255;

    /// <summary>
    /// The most lines a server may send before its identification. Default 1,024, which is OpenSSH's value.
    /// </summary>
    public int MaxLinesBeforeIdentification
    {
        get;
        init => field = Checked(value);
    } = 1_024;

    /// <summary>
    /// The longest line in bytes that a server may send before its identification. Default 8,192, which is OpenSSH's value.
    /// </summary>
    public int MaxLineLengthBeforeIdentification
    {
        get;
        init => field = Checked(value);
    } = 8_192;

    /// <summary>
    /// The longest packet in bytes, as its length field states it. Default 256 KiB, which is OpenSSH's value. It is at least
    /// 35,000, the length that RFC 4253 section 6.1 asks every implementation to take.
    /// </summary>
    public int MaxPacketLength
    {
        get;
        init => field = Checked(value, SmallestPacketLength);
    } = 256 * 1024;

    /// <summary>The longest list of names in bytes, such as the algorithms a peer offers. Default 32 KiB.</summary>
    public int MaxNameListLength
    {
        get;
        init => field = Checked(value);
    } = 32 * 1024;

    /// <summary>The most replies this side owes a peer that does not read them. Default 1,024.</summary>
    /// <remarks>
    /// A Telnet session counts all the answers to one read, which has up to 16 KiB, before the first of them can leave. There the
    /// limit has to be above what a server asks at once.
    /// </remarks>
    public int MaxPendingReplies
    {
        get;
        init => field = Checked(value);
    } = 1_024;

    /// <summary>The longest answer of a proxy in bytes. Default 16 KiB.</summary>
    public int MaxProxyResponseLength
    {
        get;
        init => field = Checked(value);
    } = 16 * 1024;

    /// <summary>
    /// The longest sub-negotiation of a Telnet server in bytes: what stands between <c>IAC SB</c> and <c>IAC SE</c>, its option
    /// included and a doubled 255 counted once. Default 4,096. It is at least 64.
    /// </summary>
    public int MaxSubnegotiationLength
    {
        get;
        init => field = Checked(value, SmallestSubnegotiationLength);
    } = 4_096;

    /// <summary>The longest line of a <c>known_hosts</c> file in bytes. Default 64 KiB.</summary>
    public int MaxKnownHostsLineLength
    {
        get;
        init => field = Checked(value);
    } = 64 * 1024;

    /// <summary>The longest <c>known_hosts</c> file in bytes. Default 64 MiB.</summary>
    public int MaxKnownHostsFileLength
    {
        get;
        init => field = Checked(value);
    } = 64 * 1024 * 1024;

    /// <summary>The longest private key file in bytes. Default 1 MiB, which is OpenSSH's value.</summary>
    public int MaxKeyFileLength
    {
        get;
        init => field = Checked(value);
    } = 1024 * 1024;

    /// <summary>The most rounds of bcrypt that a private key file may ask for. Default 2,048.</summary>
    public int MaxKeyDerivationRounds
    {
        get;
        init => field = Checked(value);
    } = 2_048;

    /// <summary>
    /// The most iterations of PBKDF2 that a private key file may ask for. Default 10,000,000, which take from one to several
    /// seconds.
    /// </summary>
    public int MaxKeyDerivationIterations
    {
        get;
        init => field = Checked(value);
    } = 10_000_000;

    /// <summary>
    /// The most memory in bytes that a private key file of PuTTY may ask for, whose passphrase goes through Argon2. Default
    /// 256 MiB. PuTTY's own files ask for 8 MiB.
    /// </summary>
    public int MaxKeyDerivationMemory
    {
        get;
        init => field = Checked(value);
    } = 256 * 1024 * 1024;

    /// <summary>
    /// The most work that a private key file of PuTTY may ask for: the memory of Argon2 in bytes times the passes over it, which
    /// is what the time depends on. Default 4 GiB, which takes several seconds. PuTTY's own files ask for up to about 0.3 GiB.
    /// </summary>
    public long MaxKeyDerivationWork
    {
        get;
        init => field = Checked(value);
    } = 4L * 1024 * 1024 * 1024;

    /// <summary>
    /// The most lanes that a private key file of PuTTY may ask for, which is the parallelism of Argon2. Default 64. PuTTY's own
    /// files ask for one.
    /// </summary>
    public int MaxKeyDerivationParallelism
    {
        get;
        init => field = Checked(value);
    } = 64;

    /// <summary>
    /// The most entries of one kind in a certificate: of principals, of critical options and of extensions, each. Default 256,
    /// which is OpenSSH's value for the principals.
    /// </summary>
    public int MaxCertificateEntries
    {
        get;
        init => field = Checked(value);
    } = 256;

    /// <summary>The longest message in bytes to or from an SSH agent. Default 256 KiB, which is OpenSSH's value.</summary>
    public int MaxAgentMessageLength
    {
        get;
        init => field = Checked(value);
    } = 256 * 1024;

    /// <summary>The most keys an SSH agent may list. Default 2,048, which is OpenSSH's value.</summary>
    public int MaxAgentIdentities
    {
        get;
        init => field = Checked(value);
    } = 2_048;

    /// <summary>The most prompts a server may put in one request of a login. Default 64.</summary>
    public int MaxAuthenticationPrompts
    {
        get;
        init => field = Checked(value);
    } = 64;

    /// <summary>The most requests a server may make in one run of a login method. Default 64.</summary>
    public int MaxAuthenticationRequests
    {
        get;
        init => field = Checked(value);
    } = 64;

    /// <summary>The most bytes a server may send as banners in one login, all of them together. Default 64 KiB.</summary>
    public int MaxBannerLength
    {
        get;
        init => field = Checked(value);
    } = 64 * 1024;

    /// <summary>
    /// The most bytes of SSH configuration files, such as <c>~/.ssh/config</c>, that are read in one pass for one host, all of
    /// them together. A file that is included twice counts twice. Default 4 MiB.
    /// </summary>
    public int MaxConfigurationLength
    {
        get;
        init => field = Checked(value);
    } = 4 * 1024 * 1024;

    /// <summary>
    /// The most SSH configuration files that are read in one pass for one host. A file that is included twice counts twice.
    /// Default 1,024.
    /// </summary>
    public int MaxConfigurationFiles
    {
        get;
        init => field = Checked(value);
    } = 1_024;

    /// <summary>The longest line of an SSH configuration file in bytes. Default 64 KiB.</summary>
    public int MaxConfigurationLineLength
    {
        get;
        init => field = Checked(value);
    } = 64 * 1024;

    /// <summary>
    /// How deep the <c>Include</c>s of SSH configuration files may be nested. Default 16, which is OpenSSH's value.
    /// </summary>
    public int MaxConfigurationDepth
    {
        get;
        init => field = Checked(value);
    } = 16;

    /// <summary>The most jump hosts that a connection goes through on its way to the server. Default 16.</summary>
    public int MaxJumpHosts
    {
        get;
        init => field = Checked(value);
    } = 16;

    /// <summary>
    /// The most channels a connection holds at a time, whichever side opened them. A forwarded connection is one of them.
    /// Default 1,024.
    /// </summary>
    public int MaxChannels
    {
        get;
        init => field = Checked(value);
    } = 1_024;

    /// <summary>
    /// The window a channel opens with, in bytes: what its peer may send before this side has read any of it. Default 2 MiB,
    /// which is OpenSSH's value.
    /// </summary>
    public int InitialChannelWindow
    {
        get;
        init => field = Checked(value);
    } = 2 * 1024 * 1024;

    /// <summary>The largest window in bytes that a channel grows to while its reader keeps up. Default 32 MiB.</summary>
    public int MaxChannelWindow
    {
        get;
        init => field = Checked(value);
    } = 32 * 1024 * 1024;

    /// <summary>
    /// The sum in bytes that the windows of a connection's channels never pass, and so the most it buffers of what it
    /// receives. Default 256 MiB.
    /// </summary>
    public long MaxTotalWindow
    {
        get;
        init => field = Checked(value);
    } = 256L * 1024 * 1024;

    /// <summary>
    /// The most data in bytes that one packet of a channel carries, as this side announces and sends it. Default 32 KiB,
    /// which is OpenSSH's value.
    /// </summary>
    public int MaxChannelPacketLength
    {
        get;
        init => field = Checked(value);
    } = 32 * 1024;

    /// <summary>
    /// The longest message in bytes to or from an SFTP server. Default 256 KiB, which is OpenSSH's value. It is at least
    /// 34,000, the length that the protocol asks every server to take. One read or write carries at most 1,024 bytes less.
    /// </summary>
    public int MaxSftpMessageLength
    {
        get;
        init => field = Checked(value, SmallestSftpMessageLength);
    } = 256 * 1024;

    /// <summary>
    /// The most requests that an SFTP client has open at a time, cancelled ones included until their answer has come. One more
    /// waits. Default 2,048.
    /// </summary>
    public int MaxSftpRequests
    {
        get;
        init => field = Checked(value);
    } = 2_048;

    /// <summary>
    /// The most bytes that one transfer, a whole tree included, has asked for and not consumed, or sent and not seen
    /// acknowledged. A transfer comes near it where the connection is fast and the server far. Default 32 MiB.
    /// </summary>
    public int MaxTransferWindow
    {
        get;
        init => field = Checked(value);
    } = 32 * 1024 * 1024;

    /// <summary>
    /// The most entries that one listing of a directory gives, and that the download of a tree holds at a time, those of all
    /// levels together. Default 1,000,000.
    /// </summary>
    public int MaxDirectoryEntries
    {
        get;
        init => field = Checked(value);
    } = 1_000_000;

    /// <summary>
    /// The most memory in bytes for the names of those entries, counted as two bytes a character and 64 an entry. Default
    /// 256 MiB, which is OpenSSH's value.
    /// </summary>
    public int MaxDirectoryBytes
    {
        get;
        init => field = Checked(value);
    } = 256 * 1024 * 1024;

    /// <summary>
    /// The most levels of directories below the root of a tree that a transfer goes into. What lies deeper is left out and
    /// reported. Default 64, which is OpenSSH's value.
    /// </summary>
    public int MaxDirectoryDepth
    {
        get;
        init => field = Checked(value);
    } = 64;

    // In an init accessor the caller's name is the property's, which is the name the exception has to carry.
    private static int Checked(int value, int smallest = 1, [CallerMemberName] string property = "")
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(value, smallest, property);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value, Largest, property);
        return value;
    }

    private static long Checked(long value, [CallerMemberName] string property = "")
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(value, 1, property);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value, LargestLong, property);
        return value;
    }
}
