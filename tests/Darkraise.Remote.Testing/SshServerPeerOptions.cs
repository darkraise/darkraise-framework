using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Cryptography;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Testing;

// What a scripted server is, offers and allows. What is not set makes a correct server that allows everything.
[Experimental("DRREMOTE001")]
internal sealed class SshServerPeerOptions
{
    // The line without its end. The lines in front of it are text for a person, which RFC 4253 section 4.2 allows a server.
    public string Identification { get; init; } = "SSH-2.0-Peer_1.0";

    public IReadOnlyList<string> LinesBefore { get; init; } = [];

    public IReadOnlyList<SshPrivateKey> HostKeys { get; init; } = [PeerKeys.Ed25519Host];

    // Each over one of HostKeys, which proves the host then too. One over another key is passed over.
    public IReadOnlyList<SshCertificate> HostCertificates { get; init; } = [];

    public TimeProvider Time { get; init; } = TimeProvider.System;

    // What the server reads within.
    public RemoteLimits Limits { get; init; } = RemoteLimits.Default;

    // The lists of the KEXINIT, by their names on the wire, each cipher and MAC in both directions unless the direction to the
    // client has a list of its own. The server speaks all that
    // the module has, and offers what only SshAlgorithms.Legacy holds where a list names it. Null: those of SshAlgorithms.Modern,
    // and for the host key algorithms the certificate names of HostCertificates and then the plain names of what HostKeys can
    // make, ssh-rsa left out. When a client agrees on one that none of them can, the first key proves the host with an algorithm
    // of its own, and when it agrees on a certificate that there is none of, the bare key does.
    public IReadOnlyList<string>? KeyExchanges { get; init; }

    public IReadOnlyList<string>? HostKeyAlgorithms { get; init; }

    public IReadOnlyList<string>? Ciphers { get; init; }

    public IReadOnlyList<string>? Macs { get; init; }

    // What the server offers for the direction to the client, where that is something else. Null: Ciphers and Macs.
    public IReadOnlyList<string>? CiphersToClient { get; init; }

    public IReadOnlyList<string>? MacsToClient { get; init; }

    // The group that the server names in a group exchange, whatever the client asked for (RFC 4419 section 3). Group 14, so that
    // no test waits for a long power: in a group of a test's own making the exponent is as long as the modulus.
    public DiffieHellmanGroup ExchangeGroup { get; init; } = DiffieHellmanGroup.Group14;

    // What stands behind the key exchanges in the first KEXINIT, and in the later ones, where it means nothing.
    public IReadOnlyList<string> Markers { get; init; } = ["ext-info-s", "kex-strict-s", "kex-strict-s-v00@openssh.com"];

    public IReadOnlyList<string> LaterMarkers { get; init; } = [];

    // server-sig-algs, in the EXT_INFO right behind the first NEWKEYS, for a client that takes one. Null: it is not in it. A
    // server that has nothing to announce sends no EXT_INFO.
    public IReadOnlyList<string>? SignatureAlgorithms { get; init; }

    // publickey-hostbound@openssh.com with the value "0", in the same EXT_INFO: a login with a key may name the host key it goes
    // to (OpenSSH's PROTOCOL section 3.1), and one that names another than this server has shown ends the connection. Without it
    // that way to log in is an unknown method.
    public bool AnnouncesHostBound { get; init; }

    // agent-forward with the value "0", in the same EXT_INFO: the client may ask for agent forwarding by the names without
    // "@openssh.com". Without it the server takes both names all the same.
    public bool AnnouncesAgentForward { get; init; }

    // From the client's identification to the first KEXINIT, on Time.
    public TimeSpan KexInitDelay { get; init; }

    // Each KEXINIT says that a guessed message follows, and a KEXREPLY that answers nothing does.
    public bool Guesses { get; init; }

    // The server begins a key exchange whenever it has sent so many packets under the same keys.
    public long? RekeyAfterPackets { get; init; }

    // Who may log in, and with what. Keyboard-interactive asks for the password in one prompt, "Password: ".
    public string UserName { get; init; } = "user";

    public string Password { get; init; } = "password";

    // The password has expired: the method "password" asks whoever gives it for a new one, and takes this. Null: it has not.
    public string? NewPassword { get; init; }

    // Behind so many refused passwords the server names the method no more. Null names it for ever.
    public int? PasswordTries { get; init; }

    // Keyboard-interactive asks for this too, in a second request with one prompt, "Code: ", once the password was right.
    public string? Code { get; init; }

    public IReadOnlyList<SshPublicKey> UserKeys { get; init; } = [PeerKeys.Ed25519User.PublicKey];

    // The signature algorithms that the login knows, by their plain names, which hold for a certificate too. A request to log in
    // with a key by another one is refused like an unknown key. Null: those of SshAlgorithms.Modern. It says nothing to the
    // client; SignatureAlgorithms does that.
    public IReadOnlyList<string>? LoginAlgorithms { get; init; }

    // Whose certificates let the user in, by the method "publickey" too: a user's certificate that one of these signed, that is
    // valid on Time, names UserName among its principals and has no critical option, which this server knows none of.
    public IReadOnlyList<SshPublicKey> UserAuthorities { get; init; } = [];

    // The methods that a refusal names. One of them suffices, or all are needed in any order, with a partial success after
    // each but the last. "none" may be among them, and lets a client in that asks what the server accepts.
    public IReadOnlyList<string> Methods { get; init; } = ["publickey", "password", "keyboard-interactive"];

    public bool RequiresAllMethods { get; init; }

    // Sent in front of the first answer to the login.
    public string? Banner { get; init; }

    // What runs on a channel. Null: a program that sends its input back and ends with status 0 behind it.
    public Func<PeerSession, Task>? Program { get; init; }

    // True refuses a channel type, or a type of request, of a channel or of the connection.
    public Func<string, bool>? Refuses { get; init; }

    // The reason code for a channel type that Refuses refuses.
    public uint RefusalReason { get; init; } = 1;

    // Gets the name of every request of the connection that Refuses lets pass, and what stands behind its want-reply byte. What
    // it returns is what the success carries, and null refuses. It runs on the receiving loop, and what it throws ends the
    // connection as the server's own error. Null: every request is granted, a tcpip-forward of port 0 with the port 40,000 and
    // the others with nothing.
    public Func<string, ReadOnlyMemory<byte>, ReadOnlyMemory<byte>?>? GlobalRequest { get; init; }

    // How many sessions may be open at once. Those beyond are refused with reason 4.
    public int MaxSessions { get; init; } = 1_024;

    // Sees a copy of each payload before it is sealed and returns what is sent in its place: none drops it, more repeat it or
    // inject something. An empty payload makes a packet without one. The keys change behind the server's NEWKEYS where it is
    // sent. It runs on whatever flow sends, one call at a time, and what it throws ends the connection as the server's own
    // error.
    public Func<ReadOnlyMemory<byte>, IReadOnlyList<ReadOnlyMemory<byte>>>? Outgoing { get; init; }

    // Gets each packet as it leaves, whole and with its tag: what Outgoing returned and what SendAsync sends too. What it changes
    // in place is what the client gets, for the packet is sealed by then and counted. It runs as Outgoing does, and what it
    // throws ends the connection the same way.
    public Action<Memory<byte>>? Sealed { get; init; }
}
