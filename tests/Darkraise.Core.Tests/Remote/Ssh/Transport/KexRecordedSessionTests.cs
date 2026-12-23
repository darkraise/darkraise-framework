using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Ssh.Transport;

// Two first key exchanges that OpenSSH's own clients made on 2026-12-22 with a server written in Python over its `cryptography`
// package, which shares nothing with this module. Each client went on under the derived keys and opened what the server had
// sealed with them, so both had come to the same exchange hash and the same keys for both directions.
public sealed class KexRecordedSessionTests
{
    private const string ServerLine = "SSH-2.0-Peer_1.0";

    // OpenSSH 10.6p2 with curve25519-sha256 and chacha20-poly1305@openssh.com.
    private static readonly Session OpenSsh106 = new(
        ClientLine: "SSH-2.0-OpenSSH_10.6",
        Hash: HashAlgorithmName.SHA256,
        ClientKexInit: """
        FCBP2rD7T3Hh5uscqx+VFbMAAAFebWxrZW03Njh4MjU1MTktc2hhMjU2LHNudHJ1cDc2MXgyNTUxOS1zaGE1MTIsc250cnVwNzYxeDI1NTE5LXNo
        YTUxMkBvcGVuc3NoLmNvbSxjdXJ2ZTI1NTE5LXNoYTI1NixjdXJ2ZTI1NTE5LXNoYTI1NkBsaWJzc2gub3JnLGVjZGgtc2hhMi1uaXN0cDI1Nixl
        Y2RoLXNoYTItbmlzdHAzODQsZWNkaC1zaGEyLW5pc3RwNTIxLGRpZmZpZS1oZWxsbWFuLWdyb3VwLWV4Y2hhbmdlLXNoYTI1NixkaWZmaWUtaGVs
        bG1hbi1ncm91cDE2LXNoYTUxMixkaWZmaWUtaGVsbG1hbi1ncm91cDE4LXNoYTUxMixkaWZmaWUtaGVsbG1hbi1ncm91cDE0LXNoYTI1NixleHQt
        aW5mby1jLGtleC1zdHJpY3QtYy12MDBAb3BlbnNzaC5jb20AAAJdc3NoLWVkMjU1MTktY2VydC12MDFAb3BlbnNzaC5jb20sZWNkc2Etc2hhMi1u
        aXN0cDI1Ni1jZXJ0LXYwMUBvcGVuc3NoLmNvbSxlY2RzYS1zaGEyLW5pc3RwMzg0LWNlcnQtdjAxQG9wZW5zc2guY29tLGVjZHNhLXNoYTItbmlz
        dHA1MjEtY2VydC12MDFAb3BlbnNzaC5jb20sc2stc3NoLWVkMjU1MTktY2VydC12MDFAb3BlbnNzaC5jb20sc2stZWNkc2Etc2hhMi1uaXN0cDI1
        Ni1jZXJ0LXYwMUBvcGVuc3NoLmNvbSx3ZWJhdXRobi1zay1lY2RzYS1zaGEyLW5pc3RwMjU2LWNlcnQtdjAxQG9wZW5zc2guY29tLHJzYS1zaGEy
        LTUxMi1jZXJ0LXYwMUBvcGVuc3NoLmNvbSxyc2Etc2hhMi0yNTYtY2VydC12MDFAb3BlbnNzaC5jb20sc3NoLW1sZHNhNDQtZWQyNTUxOS1jZXJ0
        LHNzaC1lZDI1NTE5LGVjZHNhLXNoYTItbmlzdHAyNTYsZWNkc2Etc2hhMi1uaXN0cDM4NCxlY2RzYS1zaGEyLW5pc3RwNTIxLHNrLXNzaC1lZDI1
        NTE5QG9wZW5zc2guY29tLHNrLWVjZHNhLXNoYTItbmlzdHAyNTZAb3BlbnNzaC5jb20sd2ViYXV0aG4tc2stZWNkc2Etc2hhMi1uaXN0cDI1NkBv
        cGVuc3NoLmNvbSxyc2Etc2hhMi01MTIscnNhLXNoYTItMjU2LHNzaC1tbGRzYTQ0LWVkMjU1MTkAAABsY2hhY2hhMjAtcG9seTEzMDVAb3BlbnNz
        aC5jb20sYWVzMTI4LWdjbUBvcGVuc3NoLmNvbSxhZXMyNTYtZ2NtQG9wZW5zc2guY29tLGFlczEyOC1jdHIsYWVzMTkyLWN0cixhZXMyNTYtY3Ry
        AAAAbGNoYWNoYTIwLXBvbHkxMzA1QG9wZW5zc2guY29tLGFlczEyOC1nY21Ab3BlbnNzaC5jb20sYWVzMjU2LWdjbUBvcGVuc3NoLmNvbSxhZXMx
        MjgtY3RyLGFlczE5Mi1jdHIsYWVzMjU2LWN0cgAAANV1bWFjLTY0LWV0bUBvcGVuc3NoLmNvbSx1bWFjLTEyOC1ldG1Ab3BlbnNzaC5jb20saG1h
        Yy1zaGEyLTI1Ni1ldG1Ab3BlbnNzaC5jb20saG1hYy1zaGEyLTUxMi1ldG1Ab3BlbnNzaC5jb20saG1hYy1zaGExLWV0bUBvcGVuc3NoLmNvbSx1
        bWFjLTY0QG9wZW5zc2guY29tLHVtYWMtMTI4QG9wZW5zc2guY29tLGhtYWMtc2hhMi0yNTYsaG1hYy1zaGEyLTUxMixobWFjLXNoYTEAAADVdW1h
        Yy02NC1ldG1Ab3BlbnNzaC5jb20sdW1hYy0xMjgtZXRtQG9wZW5zc2guY29tLGhtYWMtc2hhMi0yNTYtZXRtQG9wZW5zc2guY29tLGhtYWMtc2hh
        Mi01MTItZXRtQG9wZW5zc2guY29tLGhtYWMtc2hhMS1ldG1Ab3BlbnNzaC5jb20sdW1hYy02NEBvcGVuc3NoLmNvbSx1bWFjLTEyOEBvcGVuc3No
        LmNvbSxobWFjLXNoYTItMjU2LGhtYWMtc2hhMi01MTIsaG1hYy1zaGExAAAAFW5vbmUsemxpYkBvcGVuc3NoLmNvbQAAABVub25lLHpsaWJAb3Bl
        bnNzaC5jb20AAAAAAAAAAAAAAAAA
        """,
        ServerKexInit: """
        FAABAgMEBQYHCAkKCwwNDg8AAAAuY3VydmUyNTUxOS1zaGEyNTYsa2V4LXN0cmljdC1zLXYwMEBvcGVuc3NoLmNvbQAAAAtzc2gtZWQyNTUxOQAA
        AB1jaGFjaGEyMC1wb2x5MTMwNUBvcGVuc3NoLmNvbQAAAB1jaGFjaGEyMC1wb2x5MTMwNUBvcGVuc3NoLmNvbQAAAA1obWFjLXNoYTItMjU2AAAA
        DWhtYWMtc2hhMi0yNTYAAAAEbm9uZQAAAARub25lAAAAAAAAAAAAAAAAAA==
        """,
        HostKey: "AAAAC3NzaC1lZDI1NTE5AAAAID4WrmS9Hc7CnXKXz6+QdJa9Df1aWCfbvxe+d5v+sk53",
        HashFields: "AAAAIEBjOxIVK+lsqUHZwsaJToJGXr2k/KyrKYZOoH+OKwgVAAAAIFAQ+dlZtAzIPmP8UBn4QCVDpcmEV28qOYcBfA4jgtk+",
        Secret: "AAAAIFwlytdNmFgFae7ftGnm090KU5o2fmpCA6SGkLVEWwZ4",
        ExchangeHash: "eT5KPU3gGXqEyKPJCQ0rnuNQhdXrAYQTRiVQ6UssgAk=",
        Keys:
        [
            "",
            "",
            "+/gxVBSr0B5Oz+udclcXu7eAHyiMf9k3pjsJB/8QhQrSGsb1j103e54CvQHjCpH1oR8X9DQ5S7WnqWc0NX9Yjw==",
            "IJzKGqysS267FKRTuu+7/89o5S42Xw0nnb0qb4svSqUTE0Dzl03t7Wo1dE3w23F2RV1NIDaA0GPYlVYI3MyUiw==",
            "",
            "",
        ],
        ToServer: "mVil9lxoIxZWLpNmRFQ2Virorm1xB1/b1XMCmkXN5dxjIdoiRkDVCYRf9Ts=",
        ToClient: "zgKgTIIfXTs/p7TWQGELHrFY7tHh/xrI3KJXSekj6z8J7WqmSgWWUsXmdKQ="
    );

    // OpenSSH_for_Windows 9.5p2 with ecdh-sha2-nistp521, aes256-ctr and hmac-sha2-512-etm@openssh.com.
    private static readonly Session OpenSsh95 = new(
        ClientLine: "SSH-2.0-OpenSSH_for_Windows_9.5",
        Hash: HashAlgorithmName.SHA512,
        ClientKexInit: """
        FB1/XKTGfC5VmCgUNIvN5r8AAAEOY3VydmUyNTUxOS1zaGEyNTYsY3VydmUyNTUxOS1zaGEyNTZAbGlic3NoLm9yZyxlY2RoLXNoYTItbmlzdHAy
        NTYsZWNkaC1zaGEyLW5pc3RwMzg0LGVjZGgtc2hhMi1uaXN0cDUyMSxkaWZmaWUtaGVsbG1hbi1ncm91cC1leGNoYW5nZS1zaGEyNTYsZGlmZmll
        LWhlbGxtYW4tZ3JvdXAxNi1zaGE1MTIsZGlmZmllLWhlbGxtYW4tZ3JvdXAxOC1zaGE1MTIsZGlmZmllLWhlbGxtYW4tZ3JvdXAxNC1zaGEyNTYs
        ZXh0LWluZm8tYyxrZXgtc3RyaWN0LWMtdjAwQG9wZW5zc2guY29tAAABz3NzaC1lZDI1NTE5LWNlcnQtdjAxQG9wZW5zc2guY29tLGVjZHNhLXNo
        YTItbmlzdHAyNTYtY2VydC12MDFAb3BlbnNzaC5jb20sZWNkc2Etc2hhMi1uaXN0cDM4NC1jZXJ0LXYwMUBvcGVuc3NoLmNvbSxlY2RzYS1zaGEy
        LW5pc3RwNTIxLWNlcnQtdjAxQG9wZW5zc2guY29tLHNrLXNzaC1lZDI1NTE5LWNlcnQtdjAxQG9wZW5zc2guY29tLHNrLWVjZHNhLXNoYTItbmlz
        dHAyNTYtY2VydC12MDFAb3BlbnNzaC5jb20scnNhLXNoYTItNTEyLWNlcnQtdjAxQG9wZW5zc2guY29tLHJzYS1zaGEyLTI1Ni1jZXJ0LXYwMUBv
        cGVuc3NoLmNvbSxzc2gtZWQyNTUxOSxlY2RzYS1zaGEyLW5pc3RwMjU2LGVjZHNhLXNoYTItbmlzdHAzODQsZWNkc2Etc2hhMi1uaXN0cDUyMSxz
        ay1zc2gtZWQyNTUxOUBvcGVuc3NoLmNvbSxzay1lY2RzYS1zaGEyLW5pc3RwMjU2QG9wZW5zc2guY29tLHJzYS1zaGEyLTUxMixyc2Etc2hhMi0y
        NTYAAABsY2hhY2hhMjAtcG9seTEzMDVAb3BlbnNzaC5jb20sYWVzMTI4LWN0cixhZXMxOTItY3RyLGFlczI1Ni1jdHIsYWVzMTI4LWdjbUBvcGVu
        c3NoLmNvbSxhZXMyNTYtZ2NtQG9wZW5zc2guY29tAAAAbGNoYWNoYTIwLXBvbHkxMzA1QG9wZW5zc2guY29tLGFlczEyOC1jdHIsYWVzMTkyLWN0
        cixhZXMyNTYtY3RyLGFlczEyOC1nY21Ab3BlbnNzaC5jb20sYWVzMjU2LWdjbUBvcGVuc3NoLmNvbQAAALF1bWFjLTY0LWV0bUBvcGVuc3NoLmNv
        bSx1bWFjLTEyOC1ldG1Ab3BlbnNzaC5jb20saG1hYy1zaGEyLTI1Ni1ldG1Ab3BlbnNzaC5jb20saG1hYy1zaGEyLTUxMi1ldG1Ab3BlbnNzaC5j
        b20sdW1hYy02NEBvcGVuc3NoLmNvbSx1bWFjLTEyOEBvcGVuc3NoLmNvbSxobWFjLXNoYTItMjU2LGhtYWMtc2hhMi01MTIAAACxdW1hYy02NC1l
        dG1Ab3BlbnNzaC5jb20sdW1hYy0xMjgtZXRtQG9wZW5zc2guY29tLGhtYWMtc2hhMi0yNTYtZXRtQG9wZW5zc2guY29tLGhtYWMtc2hhMi01MTIt
        ZXRtQG9wZW5zc2guY29tLHVtYWMtNjRAb3BlbnNzaC5jb20sdW1hYy0xMjhAb3BlbnNzaC5jb20saG1hYy1zaGEyLTI1NixobWFjLXNoYTItNTEy
        AAAAGm5vbmUsemxpYkBvcGVuc3NoLmNvbSx6bGliAAAAGm5vbmUsemxpYkBvcGVuc3NoLmNvbSx6bGliAAAAAAAAAAAAAAAAAA==
        """,
        ServerKexInit: """
        FAABAgMEBQYHCAkKCwwNDg8AAAAvZWNkaC1zaGEyLW5pc3RwNTIxLGtleC1zdHJpY3Qtcy12MDBAb3BlbnNzaC5jb20AAAALc3NoLWVkMjU1MTkA
        AAAKYWVzMjU2LWN0cgAAAAphZXMyNTYtY3RyAAAAHWhtYWMtc2hhMi01MTItZXRtQG9wZW5zc2guY29tAAAAHWhtYWMtc2hhMi01MTItZXRtQG9w
        ZW5zc2guY29tAAAABG5vbmUAAAAEbm9uZQAAAAAAAAAAAAAAAAA=
        """,
        HostKey: "AAAAC3NzaC1lZDI1NTE5AAAAID4WrmS9Hc7CnXKXz6+QdJa9Df1aWCfbvxe+d5v+sk53",
        HashFields: """
        AAAAhQQB5iSMIiH7toEyZboiwXGibCDjYk2ilgJ+OFVOMCheFrW+9ijkbp1sZNE98Ilnu7zzqcy349BCVva+ozH8YgczH4IAiDAmcXeu/E8+fr8D
        EGame0nvsCmvH3YsLVvPp9KGQO5fE2e6tSs+/G05pU0Fnkg0caW04G4Tzqel9UVpmhPnRrYAAACFBADMR54Gvg/OGiyz86M2mgwz3f9AjtQMrury
        mh5hfJFl6omcaSFsenh0fcgZ2DLx+yLyVBhJdmGxFAJQYcJB8FEYlABLgqq/KFbnDzoNWhtPRr+kMJY1CPmdBMaZSJkqA2MMlRS3IPJbYCkfm2sC
        YvZdK88nEuLXaolPEe2pgkdq5YLxtw==
        """,
        Secret: "AAAAQgHk8ohSAGlwpSwoO79CYWrF2PY6trFOw5FMa17q4KasZVvAkUyQHLojWQNl1l5+JpgvNnqf+D+1+LNXc4HzBPfm6A==",
        ExchangeHash: "QJ0Ql6BDHT2SuqSRUSLtLjLw+egLiJ1Pb2I45aaMwKX7mS/8sZOtWfROoXspRhK94/DHXHxh8IkUppuVir9dsA==",
        Keys:
        [
            "Sk5F9CP9NVyvCzTB+zxcmA==",
            "7Lkfw5LrweGCDEnzeqb+Jw==",
            "7Wb92KrOXtgB+6jG8OJWVdoSxh+x2z4sOXJnO7YyvXc=",
            "8fjsj0koKFRgs3AOkU9oq76abzX9cbp9ZJEoy7H4LT8=",
            "D8vF7aggXWPu1Hrne3FeS4ClZZj6MEtbcYPUOD8exNgfjezfM1Aqd5F7jKlDMunD4v/9W9E65b5AD+fNvf2KzA==",
            "jsTIdNJulI7647Oh90KCvC6hATzBinQsB1JxlbhUZTNJ9+aECnFS7m6QzQq+AgQubr5slDawaQA5RHne6kNQ7A==",
        ],
        ToServer: """
        AAAAIF7eQMXGrnkW8i4DIZ6mSZBWD60Hhn/Syusap3f6Wzd8i8TYeJrEfIBMEOjJHIeyCd5oE4uBWhZhK3wLuL9OA0KRWPCLSGXQMFdV6pFTGJnR
        T4ReunLmHRFeLGL5BdLpkA==
        """,
        ToClient: """
        AAAAIEpvD+/b1i1yXvyWFag22/xWVLVhbSDZf7DyEDVEdN/EJqfxSgiMGhbOb/sQ+0LBF1Wi+L1PZp9zbzbazl4iXb+/qz4kmm4TQYOuu+29cEFM
        sTPoTIdLaWz/iCZKc2WY/w==
        """
    );

    // Written down again, the lists give the very message, so no name was lost, altered or moved.
    [Theory]
    [InlineData("10.6")]
    [InlineData("9.5")]
    public void The_kexinit_of_openssh_is_read_whole(string version)
    {
        byte[] payload = Convert.FromBase64String(Recorded(version).ClientKexInit);

        KexInit read = KexInit.Read(payload, RemoteLimits.Default);

        KexLists lists = read.Lists;
        byte[] again =
        [
            20,
            .. payload[1..17],
            .. NameList(lists.KeyExchanges),
            .. NameList(lists.HostKeys),
            .. NameList(lists.CiphersToServer),
            .. NameList(lists.CiphersToClient),
            .. NameList(lists.MacsToServer),
            .. NameList(lists.MacsToClient),
            .. NameList(lists.CompressionToServer),
            .. NameList(lists.CompressionToClient),
            .. NameList([]),
            .. NameList([]),
            .. new byte[5],
        ];
        Assert.Equal(payload, again);
        Assert.Equal(payload, read.Payload.ToArray());
        Assert.False(read.FirstPacketFollows);
    }

    // What the clients printed with -v. The first names of the lists differ, so a guess would have been wrong.
    [Fact]
    public void The_two_sides_agree_on_what_openssh_said()
    {
        KexAgreement first = Agreement(OpenSsh106);
        KexAgreement second = Agreement(OpenSsh95);

        Assert.Equal(
            new KexAgreement
            {
                KeyExchange = SshKeyExchangeAlgorithm.Curve25519Sha256,
                HostKey = SshSignatureAlgorithm.Ed25519,
                CipherToServer = SshCipherAlgorithm.ChaCha20Poly1305,
                CipherToClient = SshCipherAlgorithm.ChaCha20Poly1305,
                GuessIsWrong = true,
            },
            first
        );
        Assert.Equal(
            new KexAgreement
            {
                KeyExchange = SshKeyExchangeAlgorithm.EcdhNistP521,
                HostKey = SshSignatureAlgorithm.Ed25519,
                CipherToServer = SshCipherAlgorithm.Aes256Ctr,
                CipherToClient = SshCipherAlgorithm.Aes256Ctr,
                MacToServer = SshMacAlgorithm.HmacSha512Etm,
                MacToClient = SshMacAlgorithm.HmacSha512Etm,
                GuessIsWrong = true,
            },
            second
        );
    }

    [Theory]
    [InlineData("10.6")]
    [InlineData("9.5")]
    public void The_hash_and_the_six_keys_are_those_of_openssh(string version)
    {
        Session session = Recorded(version);
        byte[] secret = Convert.FromBase64String(session.Secret);

        byte[] exchangeHash = ExchangeHash.Compute(
            session.Hash,
            Encoding.ASCII.GetBytes(session.ClientLine),
            Encoding.ASCII.GetBytes(ServerLine),
            Convert.FromBase64String(session.ClientKexInit),
            Convert.FromBase64String(session.ServerKexInit),
            Convert.FromBase64String(session.HostKey),
            Convert.FromBase64String(session.HashFields),
            secret
        );

        Assert.Equal(session.ExchangeHash, Convert.ToBase64String(exchangeHash));
        for (int i = 0; i < session.Keys.Length; i++)
        {
            byte[] key = new byte[Convert.FromBase64String(session.Keys[i]).Length];
            KeyDerivation.Derive(session.Hash, secret, exchangeHash, exchangeHash, (char)('A' + i), key);
            Assert.Equal(session.Keys[i], Convert.ToBase64String(key));
        }
    }

    // The client asks for the login and the server allows it. Both sides had strict key exchange, so these packets have the
    // sequence number 0.
    [Theory]
    [InlineData("10.6")]
    [InlineData("9.5")]
    public void The_first_packets_open_under_the_derived_ciphers(string version)
    {
        Session session = Recorded(version);
        KexAgreement agreement = Agreement(session);
        byte[] secret = Convert.FromBase64String(session.Secret);
        byte[] exchangeHash = Convert.FromBase64String(session.ExchangeHash);

        using PacketCipher toServer = KeyDerivation.CreateCipher(
            agreement,
            true,
            session.Hash,
            secret,
            exchangeHash,
            exchangeHash
        );
        using PacketCipher toClient = KeyDerivation.CreateCipher(
            agreement,
            false,
            session.Hash,
            secret,
            exchangeHash,
            exchangeHash
        );

        Assert.Equal("\u0005\0\0\0\u000cssh-userauth", Open(toServer, session.ToServer));
        Assert.Equal("\u0006\0\0\0\u000cssh-userauth", Open(toClient, session.ToClient));
    }

    private static Session Recorded(string version) => version == "10.6" ? OpenSsh106 : OpenSsh95;

    private static KexAgreement Agreement(Session session)
    {
        KexInit client = KexInit.Read(Convert.FromBase64String(session.ClientKexInit), RemoteLimits.Default);
        KexInit server = KexInit.Read(Convert.FromBase64String(session.ServerKexInit), RemoteLimits.Default);
        Assert.True(KexNegotiation.IsStrict(client.Lists, server.Lists));
        return KexNegotiation.Negotiate(client.Lists, server.Lists);
    }

    private static string Open(PacketCipher cipher, string recorded)
    {
        byte[] packet = Convert.FromBase64String(recorded);
        int length = (int)cipher.ReadLength(0, packet.AsSpan(0, cipher.HeaderSize));
        Assert.Equal(packet.Length, 4 + length + cipher.TagSize);
        Assert.True(cipher.TryOpen(0, packet));
        return Encoding.ASCII.GetString(packet, 5, length - 1 - packet[4]);
    }

    private static byte[] NameList(IReadOnlyList<string> names)
    {
        byte[] list = Encoding.ASCII.GetBytes(string.Join(',', names));
        byte[] bytes = new byte[4 + list.Length];
        BinaryPrimitives.WriteInt32BigEndian(bytes, list.Length);
        list.CopyTo(bytes, 4);
        return bytes;
    }

    // Everything in base64. HashFields is `string Q_C, string Q_S`, Secret K as an mpint, Keys those for the letters A to F
    // at the length the cipher takes, and the last two the first packet each way under them.
    private sealed record Session(
        string ClientLine,
        HashAlgorithmName Hash,
        string ClientKexInit,
        string ServerKexInit,
        string HostKey,
        string HashFields,
        string Secret,
        string ExchangeHash,
        string[] Keys,
        string ToServer,
        string ToClient
    );
}
