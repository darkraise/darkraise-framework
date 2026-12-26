using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Connections;
using Darkraise.Remote.Cryptography;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;
using static Darkraise.Tests.Remote.Peers.PeerClient;
using FiniteFieldServer = Darkraise.Tests.Remote.Ssh.Transport.FiniteFieldServer;

namespace Darkraise.Tests.Remote.Peers;

// The scripted server as a client sees it, message by message, after RFC 4252 to 4254, RFC 4256, RFC 4419 and RFC 8308. What only
// another implementation can say about it OpenSshClientTests asks.
public sealed class SshServerPeerTests
{
    private const uint Kilobyte = 1024;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // The client's half is the module's and the server's is the server's own, so the two agree on a signature, on the first
    // keys and on those of a second exchange only when both are right. An old method is one that only Legacy offers.
    [Theory(Timeout = 30_000)]
    [InlineData("mlkem768x25519-sha256", false)]
    [InlineData("curve25519-sha256", false)]
    [InlineData("curve25519-sha256@libssh.org", false)]
    [InlineData("ecdh-sha2-nistp256", false)]
    [InlineData("ecdh-sha2-nistp384", false)]
    [InlineData("ecdh-sha2-nistp521", false)]
    [InlineData("diffie-hellman-group16-sha512", true)]
    [InlineData("diffie-hellman-group18-sha512", true)]
    [InlineData("diffie-hellman-group14-sha256", true)]
    [InlineData("diffie-hellman-group-exchange-sha256", true)]
    [InlineData("diffie-hellman-group14-sha1", true)]
    public async Task Each_key_exchange_works_twice(string name, bool isOld)
    {
        await using var peer = new SshServerPeer(new SshServerPeerOptions { KeyExchanges = [name] });
        await using PeerClient client = await LogInAsync(peer, isOld ? SshAlgorithms.Legacy : SshAlgorithms.Modern);
        byte[] session = client.SessionId;
        Assert.Equal(name, SshAlgorithms.NameOf(client.Agreement!.KeyExchange));
        await client.ExchangeAsync();

        uint channel = await client.OpenAsync(3);
        await client.SendAsync(Request(channel, "shell", wantsReply: true));
        Assert.Equal(OnChannel(99, 3), await client.ReceiveAsync());
        await client.SendAsync(DataOn(channel, "ping"u8));
        Assert.Equal(DataOn(3, "ping"u8), await client.ReceiveAsync());
        Assert.Equal(session, client.SessionId);

        // The sizes that the module asks for, where it asks at all.
        (uint, uint, uint)? sizes = name == "diffie-hellman-group-exchange-sha256" ? (2048, 3072, 8192) : null;
        Assert.Equal(sizes, peer.GroupRequest);
    }

    // RFC 4419 section 3 by hand, without the module's half: 34 with three sizes, 31 with p and g, 32 with e, and 33 with K_S, f
    // and the signature over H = HASH(V_C || V_S || I_C || I_S || K_S || min || n || max || p || g || e || f || K). The group is
    // the test's, although the client asked for one of another size.
    [Fact(Timeout = 30_000)]
    public async Task A_group_exchange_goes_by_the_group_of_the_test()
    {
        var options = new SshServerPeerOptions
        {
            KeyExchanges = ["diffie-hellman-group-exchange-sha256"],
            ExchangeGroup = DiffieHellmanGroup.Group16,
        };
        BigInteger prime = FiniteFieldServer.Number(DiffieHellmanGroup.Group16.Modulus);
        BigInteger exponent = 0xB0B5;
        await using var peer = new SshServerPeer(options);
        await using PeerClient client = await ConnectAsync(peer);
        KexInit own = KexInit.Create(KexLists.Offer(SshAlgorithms.Legacy, [], ChaChaPlace.AsListed));
        await client.SendAsync(own.Payload.ToArray());
        byte[] theirs = await client.ReceiveAsync(20);
        Assert.Null(peer.GroupRequest);

        // 1,024, 2,048 and 3,072 bits.
        byte[] sizes = [0, 0, 4, 0, 0, 0, 8, 0, 0, 0, 12, 0];
        await client.SendAsync([34, .. sizes]);
        byte[] group = [.. FiniteFieldServer.Mpint(prime), .. FiniteFieldServer.Mpint(2)];
        byte[] named = [31, .. group];
        Assert.Equal(named, await client.ReceiveAsync(31));
        (uint, uint, uint)? asked = (1024, 2048, 3072);
        Assert.Equal(asked, peer.GroupRequest);

        byte[] clientValue = FiniteFieldServer.Mpint(BigInteger.ModPow(2, exponent, prime));
        await client.SendAsync([32, .. clientValue]);
        (byte[] hostKey, BigInteger number, byte[] signature) = TakeApart(await client.ReceiveAsync(33));
        Assert.Equal(PeerKeys.Ed25519Host.PublicKey.Blob.ToArray(), hostKey);
        byte[] everything =
        [
            .. Field(Encoding.ASCII.GetBytes(ClientLine)),
            .. Field(Encoding.ASCII.GetBytes(client.ServerLine)),
            .. Field(own.Payload.Span),
            .. Field(theirs),
            .. Field(hostKey),
            .. sizes,
            .. group,
            .. clientValue,
            .. FiniteFieldServer.Mpint(number),
            .. FiniteFieldServer.Mpint(BigInteger.ModPow(number, exponent, prime)),
        ];
        byte[] hash = SHA256.HashData(everything);
        Assert.True(PeerKeys.Ed25519Host.PublicKey.Verify(SshSignatureAlgorithm.Ed25519, hash, signature));
        Assert.Equal(new byte[] { 21 }, await client.ReceiveAsync());

        // `string K_S, mpint f, string signature`, and f in as few bytes as it takes.
        static (byte[] HostKey, BigInteger Number, byte[] Signature) TakeApart(byte[] reply)
        {
            var reader = new WireReader(reply.AsSpan(1), "The reply");
            byte[] hostKey = reader.ReadString().ToArray();
            BigInteger number = FiniteFieldServer.Number(reader.ReadUnsignedMpint(strict: true));
            byte[] signature = reader.ReadString().ToArray();
            reader.ExpectEnd();
            return (hostKey, number, signature);
        }
    }

    // An old MAC is one that only Legacy offers.
    [Theory(Timeout = 30_000)]
    [InlineData("aes256-gcm@openssh.com", null, false)]
    [InlineData("aes128-gcm@openssh.com", null, false)]
    [InlineData("chacha20-poly1305@openssh.com", null, false)]
    [InlineData("aes256-ctr", "hmac-sha2-512-etm@openssh.com", false)]
    [InlineData("aes256-ctr", "hmac-sha2-256-etm@openssh.com", false)]
    [InlineData("aes128-ctr", "hmac-sha2-512-etm@openssh.com", false)]
    [InlineData("aes128-ctr", "hmac-sha2-256-etm@openssh.com", false)]
    [InlineData("aes256-ctr", "hmac-sha1-etm@openssh.com", true)]
    [InlineData("aes128-ctr", "hmac-sha2-512", true)]
    [InlineData("aes256-ctr", "hmac-sha2-256", true)]
    [InlineData("aes128-ctr", "hmac-sha1", true)]
    public async Task Each_cipher_carries_packets_with_and_without_strict_key_exchange(string cipher, string? mac, bool isOld)
    {
        foreach (string[] markers in new string[][] { ["kex-strict-s"], ["kex-strict-s-v00@openssh.com"], [] })
        {
            var options = new SshServerPeerOptions
            {
                Ciphers = [cipher],
                Macs = mac is null ? ["no-such-mac"] : [mac],
                Markers = markers,
            };
            await using var peer = new SshServerPeer(options);
            await using PeerClient client = await LogInAsync(peer, isOld ? SshAlgorithms.Legacy : SshAlgorithms.Modern);
            Assert.Equal(markers.Length > 0, client.IsStrict);
            Assert.Equal(cipher, SshAlgorithms.NameOf(client.Agreement!.CipherToServer));
            Assert.Equal(mac, client.Agreement.MacToServer is { } agreed ? SshAlgorithms.NameOf(agreed) : null);
            await peer.SendAsync(Say(2, w => w.WriteString(new byte[30_000]))).WaitAsync(Token);
            Assert.Equal(30_005, (await client.ReceiveAsync(2)).Length);

            Task rekey = peer.RekeyAsync();
            await client.AnswerExchangeAsync();
            await rekey.WaitAsync(Token);
            await client.SendAsync(Global("a", wantsReply: true));
            Assert.Equal(new byte[] { 81 }, await client.ReceiveAsync());
        }
    }

    // PeerClient checks the signature of every exchange, with the algorithm that was agreed on. A server offers ssh-rsa, which is
    // RSA with SHA-1, only where its test names it.
    [Theory(Timeout = 30_000)]
    [InlineData("ssh-ed25519", 0)]
    [InlineData("ecdsa-sha2-nistp256", 1)]
    [InlineData("ecdsa-sha2-nistp384", 2)]
    [InlineData("ecdsa-sha2-nistp521", 3)]
    [InlineData("rsa-sha2-512", 4)]
    [InlineData("rsa-sha2-256", 4)]
    [InlineData("rsa-sha2-256", 5)]
    [InlineData("ssh-rsa", 4)]
    [InlineData("ssh-rsa", 5)]
    public async Task A_host_proves_itself_with_the_key_that_was_agreed_on(string algorithm, int key)
    {
        SshPrivateKey[] keys =
        [
            PeerKeys.Ed25519Host,
            PeerKeys.EcdsaP256Host,
            PeerKeys.EcdsaP384Host,
            PeerKeys.EcdsaP521Host,
            PeerKeys.RsaHost,
            PeerKeys.Rsa1024Host,
        ];
        SshPrivateKey other = key == 0 ? PeerKeys.EcdsaP256Host : PeerKeys.Ed25519Host;
        var options = new SshServerPeerOptions
        {
            HostKeys = [other, keys[key]],
            HostKeyAlgorithms = algorithm == "ssh-rsa" ? [algorithm] : null,
        };
        await using var peer = new SshServerPeer(options);
        await using PeerClient client = await ConnectAsync(peer);
        client.Lists = client.Lists with { HostKeys = [algorithm] };
        await client.ExchangeAsync();

        Assert.Equal(keys[key].PublicKey, client.HostKey);
        Assert.Equal(algorithm, SshAlgorithms.NameOf(client.Agreement!.HostKey));
        Assert.Equal(SshAlgorithms.NameOf(client.Agreement.HostKey), client.SignatureName);
    }

    [Fact]
    public void The_keys_are_what_their_names_say()
    {
        (SshPrivateKey Key, string Type, int Size)[] rows =
        [
            (PeerKeys.Ed25519Host, "ssh-ed25519", 256),
            (PeerKeys.EcdsaP256Host, "ecdsa-sha2-nistp256", 256),
            (PeerKeys.EcdsaP384Host, "ecdsa-sha2-nistp384", 384),
            (PeerKeys.EcdsaP521Host, "ecdsa-sha2-nistp521", 521),
            (PeerKeys.RsaHost, "ssh-rsa", 2048),
            (PeerKeys.Rsa1024Host, "ssh-rsa", 1024),
            (PeerKeys.OtherEd25519Host, "ssh-ed25519", 256),
            (PeerKeys.Ed25519User, "ssh-ed25519", 256),
            (PeerKeys.RsaUser, "ssh-rsa", 2048),
        ];
        foreach ((SshPrivateKey key, string type, int size) in rows)
        {
            Assert.Equal(type, key.PublicKey.KeyType);
            Assert.Equal(size, key.PublicKey.KeySize);
        }

        Assert.Equal(rows.Length, rows.Select(static row => row.Key.PublicKey).Distinct().Count());
        Assert.Same(PeerKeys.RsaHost, PeerKeys.RsaHost);
    }

    // A server whose KEXINIT names an algorithm that none of its keys can make.
    [Fact(Timeout = 30_000)]
    public async Task A_host_without_the_agreed_key_shows_its_first_one()
    {
        var options = new SshServerPeerOptions { HostKeys = [PeerKeys.RsaHost], HostKeyAlgorithms = ["ssh-ed25519"] };
        await using var peer = new SshServerPeer(options);
        await using PeerClient client = await ConnectAsync(peer);
        await client.ExchangeAsync();
        Assert.Equal("ssh-ed25519", SshAlgorithms.NameOf(client.Agreement!.HostKey));
        Assert.Equal("ssh-rsa", client.HostKey!.KeyType);
        Assert.Equal("rsa-sha2-512", client.SignatureName);
    }

    // The names are pinned as text, because the server builds them from the module's lists.
    [Fact(Timeout = 30_000)]
    public async Task What_is_not_set_makes_the_offer_of_a_modern_server()
    {
        await using var peer = new SshServerPeer();
        await using PeerClient client = await ConnectAsync(peer);
        KexInit first = KexInit.Read(await client.ReceiveAsync(20), RemoteLimits.Default);
        string[] exchanges =
        [
            "mlkem768x25519-sha256",
            "curve25519-sha256",
            "curve25519-sha256@libssh.org",
            "ecdh-sha2-nistp256",
            "ecdh-sha2-nistp384",
            "ecdh-sha2-nistp521",
        ];
        string[] ciphers =
        [
            "aes128-ctr",
            "aes128-gcm@openssh.com",
            "aes256-ctr",
            "aes256-gcm@openssh.com",
            "chacha20-poly1305@openssh.com",
        ];
        string[] macs = ["hmac-sha2-512-etm@openssh.com", "hmac-sha2-256-etm@openssh.com"];
        Assert.Equal([.. exchanges, "ext-info-s", "kex-strict-s", "kex-strict-s-v00@openssh.com"], first.Lists.KeyExchanges);
        Assert.Equal(["ssh-ed25519"], first.Lists.HostKeys);

        // Their order depends on the processor.
        Assert.Equal(ciphers, first.Lists.CiphersToClient.Order(StringComparer.Ordinal));
        Assert.Equal(first.Lists.CiphersToClient, first.Lists.CiphersToServer);
        Assert.Equal(macs, first.Lists.MacsToClient);
        Assert.Equal(macs, first.Lists.MacsToServer);
        Assert.Equal(["none"], first.Lists.CompressionToClient);
        Assert.Equal(["none"], first.Lists.CompressionToServer);
        Assert.False(first.FirstPacketFollows);

        // The whole message (RFC 4253 section 7.1): a cookie, ten lists, of which the last two are for languages, no guess and a
        // zero.
        string allCiphers = string.Join(',', first.Lists.CiphersToServer);
        string allMacs = string.Join(',', macs);
        string[] lists =
        [
            $"{string.Join(',', exchanges)},ext-info-s,kex-strict-s,kex-strict-s-v00@openssh.com",
            "ssh-ed25519",
            allCiphers,
            allCiphers,
            allMacs,
            allMacs,
            "none",
            "none",
            "",
            "",
        ];
        byte[] whole = Say(
            20,
            w =>
            {
                w.WriteBytes(first.Payload.Span[1..17]);
                foreach (string list in lists)
                {
                    w.WriteText(list);
                }

                w.WriteBoolean(false);
                w.WriteUInt32(0);
            }
        );
        Assert.Equal(whole, first.Payload.ToArray());

        // The markers belong to the first exchange alone, and the keys are those that are set by then.
        await client.ExchangeAsync(first);
        peer.HostKeys = [PeerKeys.RsaHost, PeerKeys.Ed25519Host];
        Task rekey = peer.RekeyAsync();
        KexInit second = KexInit.Read(await client.ReceiveAsync(20), RemoteLimits.Default);
        Assert.Equal(exchanges, second.Lists.KeyExchanges);
        Assert.Equal(["rsa-sha2-512", "rsa-sha2-256", "ssh-ed25519"], second.Lists.HostKeys);
        Assert.NotEqual(first.Payload[1..17].ToArray(), second.Payload[1..17].ToArray());
        await client.ExchangeAsync(second);
        await rekey.WaitAsync(Token);
    }

    // The old algorithms stand behind the others in the client's lists, and a server names none of its own accord.
    [Fact(Timeout = 30_000)]
    public async Task A_client_with_the_old_algorithms_gets_a_modern_connection_from_a_modern_server()
    {
        await using var peer = new SshServerPeer(new SshServerPeerOptions { HostKeys = [PeerKeys.RsaHost] });
        await using PeerClient client = await LogInAsync(peer, SshAlgorithms.Legacy);
        Assert.Equal("mlkem768x25519-sha256", SshAlgorithms.NameOf(client.Agreement!.KeyExchange));
        Assert.Equal("rsa-sha2-512", client.SignatureName);
        Assert.Empty(client.Agreement.LegacyAlgorithms);
        Assert.Null(peer.GroupRequest);
    }

    [Fact(Timeout = 30_000)]
    public async Task A_server_introduces_itself_as_it_is_told()
    {
        var options = new SshServerPeerOptions
        {
            Identification = "SSH-2.0-Old_1.0 with a comment",
            LinesBefore = ["No entry for \u00e4nyone.", ""],
        };
        await using var peer = new SshServerPeer(options);
        await using PeerClient client = await ConnectAsync(peer);
        Assert.Equal(["No entry for \u00e4nyone.", ""], client.LinesBefore);
        Assert.Equal("SSH-2.0-Old_1.0 with a comment", client.ServerLine);
        await client.ExchangeAsync();
    }

    // RFC 8308 sections 2.1 and 2.4: right behind the first NEWKEYS, and only to a client that says it takes one.
    [Theory(Timeout = 30_000)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Extensions_follow_the_first_newkeys(bool isSet, bool isTaken)
    {
        var options = new SshServerPeerOptions { SignatureAlgorithms = isSet ? ["rsa-sha2-256", "ssh-ed25519"] : null };
        await using var peer = new SshServerPeer(options);
        await using PeerClient client = await ConnectAsync(peer);
        if (!isTaken)
        {
            client.Lists = client.Lists with { KeyExchanges = ["curve25519-sha256", "kex-strict-c"] };
        }

        await client.ExchangeAsync();
        if (isSet && isTaken)
        {
            byte[] expected = Say(
                7,
                w =>
                {
                    w.WriteUInt32(1);
                    w.WriteText("server-sig-algs");
                    w.WriteText("rsa-sha2-256,ssh-ed25519");
                }
            );
            Assert.Equal(expected, await client.ReceiveAsync());
        }

        await client.LogInAsync();
        await client.ExchangeAsync();
        await client.SendAsync(Global("a", wantsReply: true));
        Assert.Equal(new byte[] { 81 }, await client.ReceiveAsync());
    }

    // RFC 9987 section 7: the name of the extension, and the version "0".
    [Theory(Timeout = 30_000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Agent_forwarding_is_announced_in_the_same_message(bool hasAlgorithms)
    {
        var options = new SshServerPeerOptions
        {
            SignatureAlgorithms = hasAlgorithms ? ["ssh-ed25519"] : null,
            AnnouncesAgentForward = true,
        };
        await using var peer = new SshServerPeer(options);
        await using PeerClient client = await ConnectAsync(peer);

        await client.ExchangeAsync();

        byte[] expected = Say(
            7,
            w =>
            {
                w.WriteUInt32(hasAlgorithms ? 2u : 1u);
                if (hasAlgorithms)
                {
                    w.WriteText("server-sig-algs");
                    w.WriteText("ssh-ed25519");
                }

                w.WriteText("agent-forward");
                w.WriteText("0");
            }
        );
        Assert.Equal(expected, await client.ReceiveAsync());
        await client.LogInAsync();
    }

    [Fact(Timeout = 30_000)]
    public async Task The_first_kexinit_waits_from_the_clients_identification_on()
    {
        var clock = new ManualClock();
        var options = new SshServerPeerOptions { Time = clock, KexInitDelay = TimeSpan.FromMilliseconds(600) };
        await using var peer = new SshServerPeer(options);
        await using var client = new PeerClient(await ReachAsync(peer.Route));
        await client.ReadIdentificationAsync();
        clock.Advance(TimeSpan.FromSeconds(10));
        await client.SayIdentificationAsync();
        await clock.AdvanceWhenArmedAsync(TimeSpan.FromMilliseconds(599));
        Task<byte[]> first = client.ReceiveAsync(20);
        Assert.False(first.IsCompleted);

        clock.Advance(TimeSpan.FromMilliseconds(1));
        await client.ExchangeAsync(KexInit.Read(await first, RemoteLimits.Default));

        // A later one does not.
        Task rekey = peer.RekeyAsync();
        await client.AnswerExchangeAsync();
        await rekey.WaitAsync(Token);
    }

    // RFC 4253 section 7: a guess is wrong when the first names differ, and then one packet is dropped.
    [Fact(Timeout = 30_000)]
    public async Task A_server_that_guesses_sends_a_reply_behind_its_kexinit()
    {
        var options = new SshServerPeerOptions { Guesses = true, KeyExchanges = ["ecdh-sha2-nistp256", "curve25519-sha256"] };
        await using var peer = new SshServerPeer(options);
        await using PeerClient client = await ConnectAsync(peer);
        KexInit first = KexInit.Read(await client.ReceiveAsync(20), RemoteLimits.Default);
        Assert.True(first.FirstPacketFollows);
        await client.ExchangeAsync(first);
        Assert.Equal(1, client.DroppedGuesses);
        await client.LogInAsync();
    }

    // A client that guesses wrong has its packet dropped as well.
    [Fact(Timeout = 30_000)]
    public async Task A_wrong_guess_of_the_client_is_dropped()
    {
        await using var peer = new SshServerPeer();
        await using PeerClient client = await ConnectAsync(peer);
        client.Lists = client.Lists with { KeyExchanges = ["ecdh-sha2-nistp256", "curve25519-sha256"] };
        client.Guess = Say(30, w => w.WriteString("no key of any method"u8));
        await client.ExchangeAsync();
        await client.LogInAsync();
    }

    // RFC 4253 section 9: from its KEXINIT to its NEWKEYS a side sends nothing else, and what waits leaves behind them.
    [Fact(Timeout = 30_000)]
    public async Task In_an_exchange_the_server_sends_nothing_else()
    {
        var goes = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var written = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var options = new SshServerPeerOptions
        {
            Program = async session =>
            {
                await goes.Task;
                await session.Output.WriteAsync("late"u8.ToArray());
                written.SetResult();
            },
        };
        await using var peer = new SshServerPeer(options);
        await using PeerClient client = await LogInAsync(peer);
        uint channel = await client.OpenAsync(3);
        await client.SendAsync(Request(channel, "shell", wantsReply: false));

        Task rekey = peer.RekeyAsync();
        KexInit theirs = KexInit.Read(await client.ReceiveAsync(20), RemoteLimits.Default);
        goes.SetResult();
        await written.Task.WaitAsync(Token);

        // What the test sends itself does leave.
        await peer.SendAsync(Say(4, static _ => { })).WaitAsync(Token);
        Assert.Equal(new byte[] { 4 }, await client.ReceiveAsync());
        Assert.False(rekey.IsCompleted);
        await client.ExchangeAsync(theirs);
        await rekey.WaitAsync(Token);
        Assert.Equal(DataOn(3, "late"u8), await client.ReceiveAsync());
        Assert.Equal(OnChannel(96, 3), await client.ReceiveAsync());
        Assert.Equal(OnChannel(97, 3), await client.ReceiveAsync());
    }

    // Both KEXINITs cross, and one exchange comes of them.
    [Fact(Timeout = 30_000)]
    public async Task Both_sides_may_begin_an_exchange_at_once()
    {
        await using var peer = new SshServerPeer();
        await using PeerClient client = await LogInAsync(peer);
        for (int round = 0; round < 20; round++)
        {
            Task rekey = peer.RekeyAsync();
            await client.ExchangeAsync();
            await rekey.WaitAsync(Token);
        }

        for (int count = 0; count < 21; count++)
        {
            _ = await peer.ReceivedAsync(21, Token);
        }

        Task<byte[]> more = peer.ReceivedAsync(21, Token);
        await client.SendAsync(Global("a", wantsReply: true));
        Assert.Equal(new byte[] { 81 }, await client.ReceiveAsync());
        Assert.False(more.IsCompleted);
    }

    [Fact(Timeout = 30_000)]
    public async Task A_server_rekeys_by_itself_after_so_many_packets()
    {
        await using var peer = new SshServerPeer(new SshServerPeerOptions { RekeyAfterPackets = 5 });
        await using PeerClient client = await LogInAsync(peer);

        // It has sent SERVICE_ACCEPT and USERAUTH_SUCCESS under its first keys.
        for (int exchange = 0; exchange < 3; exchange++)
        {
            for (int packet = exchange == 0 ? 2 : 0; packet < 5; packet++)
            {
                await client.SendAsync(Global("a", wantsReply: true));
                Assert.Equal(new byte[] { 81 }, await client.ReceiveAsync());
            }

            await client.AnswerExchangeAsync();
        }
    }

    // RFC 4252 sections 5.1 and 5.2.
    [Fact(Timeout = 30_000)]
    public async Task A_refused_login_names_the_methods()
    {
        var options = new SshServerPeerOptions { Methods = ["publickey", "password"] };
        await using var peer = new SshServerPeer(options);
        await using PeerClient client = await ConnectAsync(peer);
        await client.ExchangeAsync();
        await client.AskForServiceAsync();
        byte[] refusal = Say(
            51,
            w =>
            {
                w.WriteText("publickey,password");
                w.WriteBoolean(false);
            }
        );
        byte[][] refused =
        [
            Login("none"),
            Login("password", Password("wrong")),
            Login("password", Password("password"), user: "root"),
            Login("password", Password("password"), service: "ssh-something"),
            Login(
                "password",
                w =>
                {
                    w.WriteBoolean(true);
                    w.WriteText("password");
                    w.WriteText("new password");
                }
            ),
            Login("keyboard-interactive", Interactive),
            Login("hostbased", w => w.WriteText("anything")),
        ];
        foreach (byte[] request in refused)
        {
            await client.SendAsync(request);
            Assert.Equal(refusal, await client.ReceiveAsync());
        }

        await client.SendAsync(Login("password", Password("password")));
        Assert.Equal(new byte[] { 52 }, await client.ReceiveAsync());

        // Behind the success a request is ignored, not refused.
        await client.SendAsync(Login("none"));
        await client.SendAsync(Global("a", wantsReply: true));
        Assert.Equal(new byte[] { 81 }, await client.ReceiveAsync());
    }

    [Fact(Timeout = 30_000)]
    public async Task A_server_can_let_everybody_in()
    {
        await using var peer = new SshServerPeer(new SshServerPeerOptions { Methods = ["none"] });
        await using PeerClient client = await ConnectAsync(peer);
        await client.ExchangeAsync();
        await client.AskForServiceAsync();
        await client.SendAsync(Login("none", user: "somebody else"));
        byte[] refusal = Say(
            51,
            w =>
            {
                w.WriteText("");
                w.WriteBoolean(false);
            }
        );
        Assert.Equal(refusal, await client.ReceiveAsync());
        await client.SendAsync(Login("none"));
        Assert.Equal(new byte[] { 52 }, await client.ReceiveAsync());
    }

    // RFC 4252 section 7: the question first, and the signature over the session id and the request.
    [Fact(Timeout = 30_000)]
    public async Task A_key_logs_in_with_a_signature_that_holds()
    {
        var options = new SshServerPeerOptions
        {
            UserKeys = [PeerKeys.Ed25519User.PublicKey, PeerKeys.RsaUser.PublicKey],
            SignatureAlgorithms = ["ssh-ed25519", "rsa-sha2-256"],
        };
        (SshPrivateKey Key, string Algorithm, bool IsTaken)[] rows =
        [
            (PeerKeys.Ed25519User, "ssh-ed25519", true),
            (PeerKeys.RsaUser, "rsa-sha2-256", true),
            (PeerKeys.RsaUser, "rsa-sha2-512", false),
            (PeerKeys.RsaUser, "ssh-rsa", false),
            (PeerKeys.Ed25519User, "rsa-sha2-256", false),
            (PeerKeys.OtherEd25519Host, "ssh-ed25519", false),
        ];
        foreach ((SshPrivateKey key, string algorithm, bool isTaken) in rows)
        {
            await using var peer = new SshServerPeer(options);
            await using PeerClient client = await ConnectAsync(peer);
            await client.ExchangeAsync();
            _ = await client.ReceiveAsync(7);
            await client.AskForServiceAsync();
            await client.SendAsync(Login("publickey", Key(key, algorithm, isSigned: false)));
            if (!isTaken)
            {
                _ = await client.ReceiveAsync(51);
                continue;
            }

            byte[] wouldDo = Say(
                60,
                w =>
                {
                    w.WriteText(algorithm);
                    w.WriteString(key.PublicKey.Blob.Span);
                }
            );
            Assert.Equal(wouldDo, await client.ReceiveAsync());
            Assert.True(SshSignatureAlgorithms.TryParse(algorithm, out SshSignatureAlgorithm signs));
            byte[] request = Login("publickey", Key(key, algorithm, isSigned: true));
            byte[] signed = [.. Field(client.SessionId), .. request];

            byte[] wrong = key.Sign(signs, [.. signed, 0]);
            await client.SendAsync([.. request, .. Field(wrong)]);
            _ = await client.ReceiveAsync(51);
            byte[] right = key.Sign(signs, signed);
            await client.SendAsync([.. request, .. Field(right)]);
            Assert.Equal(new byte[] { 52 }, await client.ReceiveAsync());
        }
    }

    // RFC 4252 section 7 has a server simply reject such a request, as it does one with an unknown key. ssh-rsa, which is RSA
    // with SHA-1, is known where the test names it.
    [Fact(Timeout = 30_000)]
    public async Task A_login_by_an_algorithm_that_the_server_does_not_know_is_refused_and_noted()
    {
        (string[]? Known, (string Name, bool IsTaken)[] Asked)[] rows =
        [
            (null, [("ssh-rsa", false), ("rsa-sha2-256", true), ("no-such@peer.test", false), ("rsa-sha2-512", true)]),
            (["ssh-rsa"], [("rsa-sha2-512", false), ("ssh-rsa", true), ("rsa-sha2-256", false)]),
        ];
        foreach ((string[]? known, (string Name, bool IsTaken)[] asked) in rows)
        {
            var options = new SshServerPeerOptions { UserKeys = [PeerKeys.RsaUser.PublicKey], LoginAlgorithms = known };
            await using var peer = new SshServerPeer(options);
            await using PeerClient client = await ConnectAsync(peer);
            await client.ExchangeAsync();
            await client.AskForServiceAsync();
            Assert.Empty(peer.RefusedAlgorithms);
            foreach ((string name, bool isTaken) in asked)
            {
                await client.SendAsync(Login("publickey", Key(PeerKeys.RsaUser, name, isSigned: false)));
                _ = await client.ReceiveAsync(isTaken ? (byte)60 : (byte)51);
            }

            string[] refused = [.. asked.Where(static row => !row.IsTaken).Select(static row => row.Name)];
            Assert.Equal(refused, peer.RefusedAlgorithms);
        }
    }

    // A wrong signature is noted as well, and what is no login with a key is not.
    [Fact(Timeout = 30_000)]
    public async Task A_key_logs_in_with_ssh_rsa_where_the_test_says_so()
    {
        var options = new SshServerPeerOptions { UserKeys = [PeerKeys.RsaUser.PublicKey], LoginAlgorithms = ["ssh-rsa"] };
        await using var peer = new SshServerPeer(options);
        await using PeerClient client = await ConnectAsync(peer);
        await client.ExchangeAsync();
        await client.AskForServiceAsync();
        await client.SendAsync(Login("password", Password("wrong")));
        _ = await client.ReceiveAsync(51);

        byte[] request = Login("publickey", Key(PeerKeys.RsaUser, "ssh-rsa", isSigned: true));
        byte[] signed = [.. Field(client.SessionId), .. request];
        byte[] wrong = PeerKeys.RsaUser.Sign(SshSignatureAlgorithm.RsaSha256, signed);
        await client.SendAsync([.. request, .. Field(wrong)]);
        _ = await client.ReceiveAsync(51);
        byte[] right = PeerKeys.RsaUser.Sign(SshSignatureAlgorithm.RsaSha1, signed);
        await client.SendAsync([.. request, .. Field(right)]);
        Assert.Equal(new byte[] { 52 }, await client.ReceiveAsync());
        Assert.Equal(["ssh-rsa"], peer.RefusedAlgorithms);
    }

    // The login knows a certificate by the algorithm that its key signs with, and notes the name that the client gave.
    [Fact(Timeout = 30_000)]
    public async Task What_a_login_knows_holds_for_certificates_too()
    {
        SshPrivateKey authority = PeerKeys.OtherEd25519Host;
        byte[] certificate = new CertificateBuilder(PeerKeys.RsaUser.PublicKey, authority).Blob();
        var options = new SshServerPeerOptions { UserAuthorities = [authority.PublicKey], LoginAlgorithms = ["rsa-sha2-256"] };
        await using var peer = new SshServerPeer(options);
        await using PeerClient client = await ConnectAsync(peer);
        await client.ExchangeAsync();
        await client.AskForServiceAsync();

        await client.SendAsync(Question("rsa-sha2-512-cert-v01@openssh.com"));
        _ = await client.ReceiveAsync(51);
        await client.SendAsync(Question("rsa-sha2-256-cert-v01@openssh.com"));
        _ = await client.ReceiveAsync(60);
        Assert.Equal(["rsa-sha2-512-cert-v01@openssh.com"], peer.RefusedAlgorithms);

        byte[] Question(string name) =>
            Login(
                "publickey",
                w =>
                {
                    w.WriteBoolean(false);
                    w.WriteText(name);
                    w.WriteString(certificate);
                }
            );
    }

    // RFC 4256: one prompt whose answer is not echoed. Another number of answers than prompts is a refusal.
    [Fact(Timeout = 30_000)]
    public async Task Keyboard_interactive_asks_for_the_password()
    {
        await using var peer = new SshServerPeer();
        await using PeerClient client = await ConnectAsync(peer);
        await client.ExchangeAsync();
        await client.AskForServiceAsync();
        byte[] question = Say(
            60,
            w =>
            {
                w.WriteText("");
                w.WriteText("");
                w.WriteText("");
                w.WriteUInt32(1);
                w.WriteText("Password: ");
                w.WriteBoolean(false);
            }
        );
        foreach (string[] answers in new string[][] { ["wrong"], [], ["password", "password"] })
        {
            await client.SendAsync(Login("keyboard-interactive", Interactive));
            Assert.Equal(question, await client.ReceiveAsync());
            await client.SendAsync(Answers(answers));
            _ = await client.ReceiveAsync(51);
        }

        // Another request ends the prompt.
        await client.SendAsync(Login("keyboard-interactive", Interactive));
        Assert.Equal(question, await client.ReceiveAsync());
        await client.SendAsync(Login("none"));
        _ = await client.ReceiveAsync(51);
        await client.SendAsync(Login("keyboard-interactive", Interactive));
        Assert.Equal(question, await client.ReceiveAsync());
        await client.SendAsync(Answers("password"));
        Assert.Equal(new byte[] { 52 }, await client.ReceiveAsync());
    }

    [Fact(Timeout = 30_000)]
    public async Task All_methods_can_be_needed_with_a_partial_success_after_each()
    {
        await using var peer = new SshServerPeer(new SshServerPeerOptions { RequiresAllMethods = true, Banner = "Hello.\n" });
        await using PeerClient client = await ConnectAsync(peer);
        await client.ExchangeAsync();
        await client.AskForServiceAsync();
        await client.SendAsync(Login("none"));
        byte[] banner = Say(
            53,
            w =>
            {
                w.WriteText("Hello.\n");
                w.WriteText("");
            }
        );
        Assert.Equal(banner, await client.ReceiveAsync());
        Assert.Equal(Refusal("publickey,password,keyboard-interactive", isPartial: false), await client.ReceiveAsync());

        await client.SendAsync(Login("password", Password("password")));
        Assert.Equal(Refusal("publickey,keyboard-interactive", isPartial: true), await client.ReceiveAsync());
        await client.SendAsync(Login("password", Password("password")));
        Assert.Equal(Refusal("publickey,keyboard-interactive", isPartial: false), await client.ReceiveAsync());
        await client.SendAsync(Login("keyboard-interactive", Interactive));
        _ = await client.ReceiveAsync(60);
        await client.SendAsync(Answers("password"));
        Assert.Equal(Refusal("publickey", isPartial: true), await client.ReceiveAsync());

        byte[] request = Login("publickey", Key(PeerKeys.Ed25519User, "ssh-ed25519", isSigned: true));
        byte[] signed = [.. Field(client.SessionId), .. request];
        byte[] signature = PeerKeys.Ed25519User.Sign(SshSignatureAlgorithm.Ed25519, signed);
        await client.SendAsync([.. request, .. Field(signature)]);
        Assert.Equal(new byte[] { 52 }, await client.ReceiveAsync());

        static byte[] Refusal(string methods, bool isPartial) =>
            Say(
                51,
                w =>
                {
                    w.WriteText(methods);
                    w.WriteBoolean(isPartial);
                }
            );
    }

    // RFC 4254 section 6, all that a client asks of a session, as the program on it finds it.
    [Fact(Timeout = 30_000)]
    public async Task A_program_sees_what_the_client_asked_for()
    {
        var started = new TaskCompletionSource<PeerSession>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ends = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var options = new SshServerPeerOptions
        {
            Program = session =>
            {
                started.SetResult(session);
                return ends.Task;
            },
        };
        await using var peer = new SshServerPeer(options);
        await using PeerClient client = await LogInAsync(peer);
        uint channel = await client.OpenAsync(3);
        Assert.Equal(1, peer.OpenSessions);
        await client.SendAsync(Request(channel, "pty-req", wantsReply: true, PtyOf("xterm", 80, 24, 640, 480)));
        await client.SendAsync(Request(channel, "env", wantsReply: true, Variable("LANG", "C")));
        await client.SendAsync(Request(channel, "env", wantsReply: false, Variable("LANG", "en")));
        await client.SendAsync(Request(channel, "exec", wantsReply: true, w => w.WriteText("ls -l")));
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(OnChannel(99, 3), await client.ReceiveAsync());
        }

        PeerSession session = await started.Task.WaitAsync(Token);
        Assert.Equal("session", session.ChannelType);
        Assert.Null(session.Target);
        Assert.Equal("exec", session.Start);
        Assert.Equal("ls -l", session.Argument);
        Assert.Equal("xterm", session.TerminalType);
        Assert.Equal(new TerminalSize(80, 24, 640, 480), session.Size);
        Assert.Equal("en", Assert.Single(session.Environment).Value);
        Assert.Empty(session.Signals);

        // The first three want no reply and get none; an unknown request is refused, and so is a second program.
        await client.SendAsync(Request(channel, "window-change", wantsReply: false, SizeOf(100, 50, 0, 0)));
        await client.SendAsync(Request(channel, "signal", wantsReply: false, w => w.WriteText("INT")));
        await client.SendAsync(Request(channel, "signal", wantsReply: false, w => w.WriteText("TERM")));
        await client.SendAsync(Request(channel, "break", wantsReply: true, w => w.WriteUInt32(500)));
        Assert.Equal(OnChannel(99, 3), await client.ReceiveAsync());
        await client.SendAsync(Request(channel, "x11-req", wantsReply: true));
        Assert.Equal(OnChannel(100, 3), await client.ReceiveAsync());
        await client.SendAsync(Request(channel, "shell", wantsReply: true));
        Assert.Equal(OnChannel(100, 3), await client.ReceiveAsync());
        Assert.Equal(new TerminalSize(100, 50), session.Size);
        Assert.Equal(["INT", "TERM"], session.Signals);

        // It ends without a word about how.
        ends.SetResult();
        Assert.Equal(OnChannel(96, 3), await client.ReceiveAsync());
        Assert.Equal(OnChannel(97, 3), await client.ReceiveAsync());
        Assert.Equal(1, peer.OpenSessions);
        await client.SendAsync(OnChannel(97, channel));
        _ = await peer.ReceivedAsync(97, Token);
        Assert.Equal(0, peer.OpenSessions);
    }

    // The name of RFC 9987 section 7 and the older one, which OpenSSH uses. They are for a session alone.
    [Fact(Timeout = 30_000)]
    public async Task Agent_forwarding_is_granted_by_both_of_its_names()
    {
        var options = new SshServerPeerOptions
        {
            Program = static session => session.Input.ReadExactlyAsync(new byte[1]).AsTask(),
        };
        await using var peer = new SshServerPeer(options);
        await using PeerClient client = await LogInAsync(peer);
        uint session = await client.OpenAsync(3);
        await client.SendAsync(Open(4, "direct-tcpip", fields: TargetOf("db.internal", 5432)));
        uint tunnel = BinaryPrimitives.ReadUInt32BigEndian((await client.ReceiveAsync(91)).AsSpan(5));
        foreach (string name in new[] { "auth-agent-req@openssh.com", "agent-req" })
        {
            await client.SendAsync(Request(session, name, wantsReply: true));
            Assert.Equal(OnChannel(99, 3), await client.ReceiveAsync());
            await client.SendAsync(Request(session, name, wantsReply: false));
            await client.SendAsync(Request(tunnel, name, wantsReply: true));
            Assert.Equal(OnChannel(100, 4), await client.ReceiveAsync());
        }

        await using var strict = new SshServerPeer(new SshServerPeerOptions { Refuses = static name => name == "agent-req" });
        await using PeerClient other = await LogInAsync(strict);
        session = await other.OpenAsync(3);
        await other.SendAsync(Request(session, "agent-req", wantsReply: true));
        Assert.Equal(OnChannel(100, 3), await other.ReceiveAsync());
    }

    [Fact(Timeout = 30_000)]
    public async Task A_program_reports_how_it_ended()
    {
        var options = new SshServerPeerOptions
        {
            Program = static async session =>
            {
                await session.Output.WriteAsync("out"u8.ToArray());
                await session.Error.WriteAsync("err"u8.ToArray());
                await (session.Argument == "signal" ? session.ExitBySignalAsync("KILL") : session.ExitAsync(0xC000013A));
            },
        };
        await using var peer = new SshServerPeer(options);
        await using PeerClient client = await LogInAsync(peer);
        foreach (string how in new[] { "status", "signal" })
        {
            uint channel = await client.OpenAsync(3);
            await client.SendAsync(Request(channel, "subsystem", wantsReply: false, w => w.WriteText(how)));
            byte[] error = Say(
                95,
                w =>
                {
                    w.WriteUInt32(3);
                    w.WriteUInt32(1);
                    w.WriteText("err");
                }
            );
            byte[] exit =
                how == "status"
                    ? Request(3, "exit-status", wantsReply: false, w => w.WriteUInt32(0xC000013A))
                    : Request(
                        3,
                        "exit-signal",
                        wantsReply: false,
                        w =>
                        {
                            w.WriteText("KILL");
                            w.WriteBoolean(false);
                            w.WriteText("");
                            w.WriteText("");
                        }
                    );
            Assert.Equal(DataOn(3, "out"u8), await client.ReceiveAsync());
            Assert.Equal(error, await client.ReceiveAsync());
            Assert.Equal(exit, await client.ReceiveAsync());
            Assert.Equal(OnChannel(96, 3), await client.ReceiveAsync());
            Assert.Equal(OnChannel(97, 3), await client.ReceiveAsync());
            await client.SendAsync(OnChannel(97, channel));
        }
    }

    // As any stream does. A server behind a tunnel has one for its connection, closes it at the end, and may be sending then:
    // it takes this for the end of the connection, and everything else for a fault.
    [Fact(Timeout = 30_000)]
    public async Task An_output_that_was_closed_says_so_to_a_late_write()
    {
        var late = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var options = new SshServerPeerOptions
        {
            Program = async session =>
            {
                session.Output.Dispose();
                try
                {
                    await session.Output.WriteAsync("late"u8.ToArray());
                    late.SetResult(null);
                }
                catch (Exception e)
                {
                    late.SetResult(e);
                }
            },
        };
        await using var peer = new SshServerPeer(options);
        await using PeerClient client = await LogInAsync(peer);
        uint channel = await client.OpenAsync(3);
        await client.SendAsync(Request(channel, "shell", wantsReply: false));

        Assert.IsType<ObjectDisposedException>(await late.Task.WaitAsync(Token));
    }

    [Fact(Timeout = 30_000)]
    public async Task A_program_may_end_its_output_and_go_on_reading()
    {
        var read = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var options = new SshServerPeerOptions
        {
            Program = async session =>
            {
                session.Output.Dispose();
                using var reader = new StreamReader(session.Input, Encoding.UTF8);
                read.SetResult(await reader.ReadToEndAsync(Token));
            },
        };
        await using var peer = new SshServerPeer(options);
        await using PeerClient client = await LogInAsync(peer);
        uint channel = await client.OpenAsync(3);
        await client.SendAsync(Request(channel, "shell", wantsReply: false));
        Assert.Equal(OnChannel(96, 3), await client.ReceiveAsync());
        await client.SendAsync(DataOn(channel, "more "u8));
        await client.SendAsync(DataOn(channel, "input"u8));
        await client.SendAsync(OnChannel(96, channel));
        Assert.Equal("more input", await read.Task.WaitAsync(Token));
        Assert.Equal(OnChannel(97, 3), await client.ReceiveAsync());
    }

    // More than the window of 2 MiB passes, each half of it given back as it comes, extended data as well.
    [Fact(Timeout = 30_000)]
    public async Task What_no_program_reads_does_not_stop_the_client()
    {
        var ends = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var options = new SshServerPeerOptions
        {
            Program = async session =>
            {
                session.Input.Dispose();
                await session.Output.WriteAsync("deaf"u8.ToArray());
                await ends.Task;
            },
        };
        await using var peer = new SshServerPeer(options);
        await using PeerClient client = await LogInAsync(peer);
        uint channel = await client.OpenAsync(3);
        await client.SendAsync(Request(channel, "shell", wantsReply: false));
        Assert.Equal(DataOn(3, "deaf"u8), await client.ReceiveAsync());
        byte[] block = new byte[32 * Kilobyte];
        byte[] extended = Say(
            95,
            w =>
            {
                w.WriteUInt32(channel);
                w.WriteUInt32(1);
                w.WriteString(block);
            }
        );
        for (int i = 0; i < 50; i++)
        {
            await client.SendAsync(DataOn(channel, block));
            await client.SendAsync(extended);
        }

        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(Adjust(3, Kilobyte * Kilobyte), await client.ReceiveAsync());
        }

        ends.SetResult();
        Assert.Equal(OnChannel(96, 3), await client.ReceiveAsync());
    }

    // RFC 4254 section 5.2 on both sides: the server stays within the client's window and packet, and gives its own back.
    [Fact(Timeout = 30_000)]
    public async Task An_echo_keeps_to_the_windows()
    {
        await using var peer = new SshServerPeer();
        await using PeerClient client = await LogInAsync(peer);
        uint channel = await client.OpenAsync(3, window: 10, maxPacket: 4);
        await client.SendAsync(Request(channel, "shell", wantsReply: false));
        await client.SendAsync(DataOn(channel, "abcdefghijklmnop"u8));
        var back = new StringBuilder();
        while (back.Length < 10)
        {
            byte[] payload = await client.ReceiveAsync(94);
            Assert.True(payload.Length is > 9 and <= 13);
            back.Append(Encoding.ASCII.GetString(payload.AsSpan(9)));
        }

        Assert.Equal("abcdefghij", back.ToString());
        Task<byte[]> next = client.ReceiveAsync(94);
        await client.SendAsync(Adjust(channel, 0));
        _ = await peer.ReceivedAsync(93, Token);
        Assert.False(next.IsCompleted);
        await client.SendAsync(Adjust(channel, 3));
        Assert.Equal(DataOn(3, "klm"u8), await next);
        await client.SendAsync(Adjust(channel, 2 * Kilobyte * Kilobyte));
        Assert.Equal(DataOn(3, "nop"u8), await client.ReceiveAsync());

        await client.SendAsync(OnChannel(96, channel));
        Assert.Equal(Request(3, "exit-status", wantsReply: false, w => w.WriteUInt32(0)), await client.ReceiveAsync());
        Assert.Equal(OnChannel(96, 3), await client.ReceiveAsync());
        Assert.Equal(OnChannel(97, 3), await client.ReceiveAsync());
        await client.SendAsync(OnChannel(97, channel));
        await client.LeaveAsync();
        await peer.Completion.WaitAsync(Token);
    }

    // The server's own window is one of 2 MiB, and half of it goes back when that half was used.
    [Fact(Timeout = 30_000)]
    public async Task An_echo_gives_the_window_back()
    {
        await using var peer = new SshServerPeer();
        await using PeerClient client = await LogInAsync(peer);
        uint channel = await client.OpenAsync(3);
        await client.SendAsync(Request(channel, "shell", wantsReply: false));
        byte[] block = new byte[32 * Kilobyte];
        RandomNumberGenerator.Fill(block);
        for (int i = 0; i < 32; i++)
        {
            await client.SendAsync(DataOn(channel, block));
        }

        var echo = new MemoryStream();
        byte[]? adjustment = null;
        while (adjustment is null || echo.Length < 32 * block.Length)
        {
            byte[] payload = await client.ReceiveAsync();
            if (payload[0] == 93)
            {
                Assert.Null(adjustment);
                adjustment = payload;
            }
            else
            {
                Assert.Equal(94, payload[0]);
                echo.Write(payload.AsSpan(9));
            }
        }

        Assert.Equal(Adjust(3, Kilobyte * Kilobyte), adjustment);
        byte[] echoed = echo.ToArray();
        for (int i = 0; i < 32; i++)
        {
            Assert.Equal(block, echoed[(i * block.Length)..((i + 1) * block.Length)]);
        }
    }

    // RFC 4254 section 5.1, with the reasons 1 to 4.
    [Fact(Timeout = 30_000)]
    public async Task An_open_is_refused_with_its_reason()
    {
        var options = new SshServerPeerOptions
        {
            MaxSessions = 1,
            Refuses = static name => name is "forbidden" or "env" or "forbidden@peer",
        };
        await using var peer = new SshServerPeer(options);
        await using PeerClient client = await LogInAsync(peer);
        uint channel = await client.OpenAsync(3);
        (string Type, Action<WireBuffer> Fields, uint Reason)[] rows =
        [
            ("forbidden", static _ => { }, 1),
            ("direct-tcpip", TargetOf("no host", 22), 2),
            ("direct-tcpip", TargetOf("host", 0), 2),
            ("auth-agent@openssh.com", static _ => { }, 3),
            ("session", static _ => { }, 4),
        ];
        foreach ((string type, Action<WireBuffer> fields, uint reason) in rows)
        {
            await client.SendAsync(Open(4, type, fields: fields));
            byte[] refusal = await client.ReceiveAsync(92);
            Assert.Equal(4u, BinaryPrimitives.ReadUInt32BigEndian(refusal.AsSpan(1)));
            Assert.Equal(reason, BinaryPrimitives.ReadUInt32BigEndian(refusal.AsSpan(5)));
        }

        // A refused request, on the channel and on the connection.
        await client.SendAsync(Request(channel, "env", wantsReply: true, Variable("A", "b")));
        Assert.Equal(OnChannel(100, 3), await client.ReceiveAsync());
        await client.SendAsync(Global("forbidden@peer", wantsReply: true));
        Assert.Equal(new byte[] { 82 }, await client.ReceiveAsync());

        // A session that both sides have closed leaves its place.
        await client.SendAsync(OnChannel(97, channel));
        Assert.Equal(OnChannel(97, 3), await client.ReceiveAsync());
        _ = await client.OpenAsync(3);
    }

    [Theory(Timeout = 30_000)]
    [InlineData(1u)]
    [InlineData(2u)]
    [InlineData(99u)]
    public async Task A_type_that_is_refused_is_refused_for_the_reason_of_the_test(uint reason)
    {
        var options = new SshServerPeerOptions { Refuses = static name => name == "direct-tcpip", RefusalReason = reason };
        await using var peer = new SshServerPeer(options);
        await using PeerClient client = await LogInAsync(peer);

        // An address that is none has a reason of its own, which does not count here.
        foreach (string host in new[] { "db.internal", "no host" })
        {
            await client.SendAsync(Open(4, "direct-tcpip", fields: TargetOf(host, 5432)));
            byte[] refusal = await client.ReceiveAsync(92);
            Assert.Equal(4u, BinaryPrimitives.ReadUInt32BigEndian(refusal.AsSpan(1)));
            Assert.Equal(reason, BinaryPrimitives.ReadUInt32BigEndian(refusal.AsSpan(5)));
        }

        _ = await client.OpenAsync(3);
    }

    // RFC 4254 section 7.1: only one who asked for port 0 is told a port. Nothing else is said about any other request.
    [Fact(Timeout = 30_000)]
    public async Task Requests_of_the_connection_are_granted_when_no_test_says_otherwise()
    {
        await using var peer = new SshServerPeer();
        await using PeerClient client = await LogInAsync(peer);

        await client.SendAsync([.. Global("tcpip-forward", wantsReply: true), .. Listening("", 0)]);
        Assert.Equal(new byte[] { 81, 0, 0, 0x9C, 0x40 }, await client.ReceiveAsync());
        await client.SendAsync([.. Global("tcpip-forward", wantsReply: false), .. Listening("", 0)]);
        await client.SendAsync([.. Global("tcpip-forward", wantsReply: true), .. Listening("localhost", 8080)]);
        Assert.Equal(new byte[] { 81 }, await client.ReceiveAsync());
        await client.SendAsync([.. Global("cancel-tcpip-forward", wantsReply: true), .. Listening("", 0)]);
        Assert.Equal(new byte[] { 81 }, await client.ReceiveAsync());
        await client.SendAsync([.. Global("streamlocal-forward@openssh.com", wantsReply: true), .. Field("/run/app.sock"u8)]);
        Assert.Equal(new byte[] { 81 }, await client.ReceiveAsync());
    }

    [Fact(Timeout = 30_000)]
    public async Task A_test_answers_the_requests_of_the_connection()
    {
        var seen = new List<string>();
        var options = new SshServerPeerOptions
        {
            Refuses = static name => name == "forbidden@peer",
            GlobalRequest = (name, body) =>
            {
                seen.Add($"{name} {Convert.ToHexString(body.Span)}");
                return name switch
                {
                    "tcpip-forward" => new ReadOnlyMemory<byte>([0, 0, 0, 7]),
                    "plain" => ReadOnlyMemory<byte>.Empty,

                    // A plain null would be an empty memory here, which grants.
                    _ => (ReadOnlyMemory<byte>?)null,
                };
            },
        };
        await using var peer = new SshServerPeer(options);
        await using PeerClient client = await LogInAsync(peer);

        await client.SendAsync([.. Global("tcpip-forward", wantsReply: true), .. Listening("a", 0)]);
        Assert.Equal(new byte[] { 81, 0, 0, 0, 7 }, await client.ReceiveAsync());
        await client.SendAsync(Global("plain", wantsReply: true));
        Assert.Equal(new byte[] { 81 }, await client.ReceiveAsync());
        await client.SendAsync(Global("quiet", wantsReply: false));
        await client.SendAsync(Global("other", wantsReply: true));
        Assert.Equal(new byte[] { 82 }, await client.ReceiveAsync());
        await client.SendAsync(Global("forbidden@peer", wantsReply: true));
        Assert.Equal(new byte[] { 82 }, await client.ReceiveAsync());
        Assert.Equal(new[] { "tcpip-forward 000000016100000000", "plain ", "quiet ", "other " }, seen);
    }

    // RFC 4254 section 5.1 the other way round. The numbers are the client's 7 and the server's own, which the client learns
    // from the open.
    [Fact(Timeout = 30_000)]
    public async Task The_server_opens_a_channel_with_a_program_on_it()
    {
        await using var peer = new SshServerPeer();
        await using PeerClient client = await LogInAsync(peer);
        byte[] extra = [.. Field("localhost"u8), 0, 0, 0x9C, 0x40];
        Task<bool> opening = peer.OpenAsync("forwarded-tcpip", extra, ProgramAsync, Token);

        byte[] open = await client.ReceiveAsync(90);
        uint number = BinaryPrimitives.ReadUInt32BigEndian(open.AsSpan(20));
        byte[] expected = [.. Open(number, "forwarded-tcpip"), .. extra];
        Assert.Equal(expected, open);
        await client.SendAsync(Confirmation(number, 7, window: 100));
        Assert.Equal(DataOn(7, "forwarded-tcpip - -"u8), await client.ReceiveAsync());
        await client.SendAsync(DataOn(number, "back"u8));
        Assert.Equal(DataOn(7, "back"u8), await client.ReceiveAsync());

        // It is no session: none is counted, and it takes no request of one.
        Assert.Equal(0, peer.OpenSessions);
        await client.SendAsync(Request(number, "shell", wantsReply: true));
        Assert.Equal(OnChannel(100, 7), await client.ReceiveAsync());

        // Both sides have to close it.
        await client.SendAsync(OnChannel(96, number));
        Assert.Equal(OnChannel(96, 7), await client.ReceiveAsync());
        Assert.Equal(OnChannel(97, 7), await client.ReceiveAsync());
        Assert.False(opening.IsCompleted);
        await client.SendAsync(OnChannel(97, number));
        Assert.True(await opening.WaitAsync(Token));
        Assert.Equal(0, peer.OpenSessions);

        static async Task ProgramAsync(PeerSession session)
        {
            string text = $"{session.ChannelType} {session.Target?.ToString() ?? "-"} {session.Start ?? "-"}";
            await session.Output.WriteAsync(Encoding.UTF8.GetBytes(text));
            byte[] back = new byte[4];
            await session.Input.ReadExactlyAsync(back);
            await session.Output.WriteAsync(back);
            Assert.Equal(0, await session.Input.ReadAsync(back));
        }
    }

    // Two at once have different numbers, and the answers may come in any order.
    [Fact(Timeout = 30_000)]
    public async Task A_channel_that_the_client_refuses_has_no_program()
    {
        int started = 0;
        await using var peer = new SshServerPeer();
        await using PeerClient client = await LogInAsync(peer);
        Task<bool> first = peer.OpenAsync("a", ReadOnlyMemory<byte>.Empty, StartedAsync, Token);
        uint firstNumber = BinaryPrimitives.ReadUInt32BigEndian((await client.ReceiveAsync(90)).AsSpan(6));
        Task<bool> second = peer.OpenAsync("b", ReadOnlyMemory<byte>.Empty, StartedAsync, Token);
        uint secondNumber = BinaryPrimitives.ReadUInt32BigEndian((await client.ReceiveAsync(90)).AsSpan(6));
        Assert.NotEqual(firstNumber, secondNumber);

        await client.SendAsync(Refusal(secondNumber));
        Assert.False(await second.WaitAsync(Token));
        Assert.False(first.IsCompleted);
        await client.SendAsync(Refusal(firstNumber));
        Assert.False(await first.WaitAsync(Token));
        Assert.Equal(0, Volatile.Read(ref started));

        // The connection goes on.
        _ = await client.OpenAsync(3);

        static byte[] Refusal(uint number) =>
            Say(
                92,
                w =>
                {
                    w.WriteUInt32(number);
                    w.WriteUInt32(1);
                    w.WriteText("no");
                    w.WriteText("");
                }
            );

        Task StartedAsync(PeerSession session)
        {
            Interlocked.Increment(ref started);
            return Task.CompletedTask;
        }
    }

    // Nobody waits for a client that has gone, whether it had taken the channel or not.
    [Theory(Timeout = 30_000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_open_of_the_server_ends_with_the_connection(bool isTaken)
    {
        await using var peer = new SshServerPeer();
        await using PeerClient client = await LogInAsync(peer);
        using var cancel = new CancellationTokenSource();
        Task<bool> opening = peer.OpenAsync("a", ReadOnlyMemory<byte>.Empty, ReadAsync, Token);
        uint number = BinaryPrimitives.ReadUInt32BigEndian((await client.ReceiveAsync(90)).AsSpan(6));

        // The token ends the wait of the one who gave it, and nothing else.
        Task<bool> abandoned = peer.OpenAsync("b", ReadOnlyMemory<byte>.Empty, ReadAsync, cancel.Token);
        _ = await client.ReceiveAsync(90);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => abandoned);
        if (isTaken)
        {
            await client.SendAsync(Confirmation(number, 7));
            await client.SendAsync(DataOn(number, "x"u8));
            Assert.Equal(DataOn(7, "x"u8), await client.ReceiveAsync());
        }

        Assert.False(opening.IsCompleted);
        await client.DisposeAsync();

        await Assert.ThrowsAsync<IOException>(() => opening.WaitAsync(Token));
        await peer.Completion.WaitAsync(Token);
        await Assert.ThrowsAsync<IOException>(() => peer.OpenAsync("c", ReadOnlyMemory<byte>.Empty, ReadAsync, Token));

        static async Task ReadAsync(PeerSession session)
        {
            byte[] data = new byte[1];
            await session.Input.ReadExactlyAsync(data);
            await session.Output.WriteAsync(data);
            _ = await session.Input.ReadAsync(data);
        }
    }

    [Fact(Timeout = 30_000)]
    public async Task A_tunnel_has_a_program_from_its_start_on()
    {
        var options = new SshServerPeerOptions
        {
            Program = static async session =>
            {
                string text = $"{session.ChannelType} {session.Target} {session.Start ?? "-"} '{session.Argument}'";
                await session.Output.WriteAsync(Encoding.UTF8.GetBytes(text));
            },
        };
        await using var peer = new SshServerPeer(options);
        await using PeerClient client = await LogInAsync(peer);
        await client.SendAsync(Open(3, "direct-tcpip", fields: TargetOf("db.internal", 5432)));
        _ = await client.ReceiveAsync(91);
        Assert.Equal(DataOn(3, "direct-tcpip db.internal:5432 - ''"u8), await client.ReceiveAsync());
        Assert.Equal(0, peer.OpenSessions);
    }

    // The hook sees the server's own payloads in their order, and what it returns leaves in place of each.
    [Fact(Timeout = 30_000)]
    public async Task What_the_hook_returns_leaves_in_place_of_a_payload()
    {
        var seen = new List<ReadOnlyMemory<byte>>();
        var options = new SshServerPeerOptions
        {
            Outgoing = payload =>
            {
                seen.Add(payload);
                return payload.Span[0] switch
                {
                    81 when seen.Count(static p => p.Span[0] == 81) == 1 => [],
                    81 => [payload, new byte[] { 2, 0, 0, 0, 0 }, payload],
                    _ => [payload],
                };
            },
        };
        await using var peer = new SshServerPeer(options);
        await using PeerClient client = await LogInAsync(peer);
        await client.SendAsync(Global("dropped", wantsReply: true));
        await client.SendAsync(Global("repeated", wantsReply: true));
        Assert.Equal(new byte[] { 81 }, await client.ReceiveAsync());
        Assert.Equal(new byte[] { 2, 0, 0, 0, 0 }, await client.ReceiveAsync());
        Assert.Equal(new byte[] { 81 }, await client.ReceiveAsync());

        // What the test sends itself is not shown to it.
        await peer.SendAsync(new byte[] { 82 }).WaitAsync(Token);
        Assert.Equal(new byte[] { 82 }, await client.ReceiveAsync());
        Assert.Equal(new byte[] { 20, 31, 21, 6, 52, 81, 81 }, seen.Select(static p => p.Span[0]).ToArray());
    }

    // The keys change behind the server's NEWKEYS, wherever the hook has put it.
    [Fact(Timeout = 30_000)]
    public async Task What_the_hook_puts_around_newkeys_has_the_old_and_the_new_keys()
    {
        var options = new SshServerPeerOptions
        {
            Markers = [],
            Outgoing = static payload =>
                payload.Span[0] == 21
                    ? [new byte[] { 2, 0, 0, 0, 0 }, payload, new byte[] { 4, 0, 0, 0, 0, 0, 0, 0, 0, 0 }]
                    : [payload],
        };
        await using var peer = new SshServerPeer(options);
        await using PeerClient client = await ConnectAsync(peer);
        client.Passes = static number => number is 2;
        await client.ExchangeAsync();
        Assert.Equal(1, client.Passed);
        Assert.Equal(10, (await client.ReceiveAsync(4)).Length);
        await client.LogInAsync();
    }

    // Every packet passes by as it stands on the wire, one that the other hook made and one that the test sends too.
    [Fact(Timeout = 30_000)]
    public async Task Each_packet_is_shown_as_it_leaves()
    {
        var seen = new List<byte[]>();
        var options = new SshServerPeerOptions
        {
            Ciphers = ["aes256-gcm@openssh.com"],
            Outgoing = static payload => payload.Span[0] == 81 ? [payload, payload] : [payload],
            Sealed = packet => seen.Add(packet.ToArray()),
        };
        await using var peer = new SshServerPeer(options);
        await using PeerClient client = await LogInAsync(peer);
        await client.SendAsync(Global("a", wantsReply: true));
        Assert.Equal(new byte[] { 81 }, await client.ReceiveAsync());
        Assert.Equal(new byte[] { 81 }, await client.ReceiveAsync());
        await peer.SendAsync(new byte[] { 82 }).WaitAsync(Token);
        Assert.Equal(new byte[] { 82 }, await client.ReceiveAsync());
        await peer.SendAsync(ReadOnlyMemory<byte>.Empty).WaitAsync(Token);

        // KEXINIT, KEXREPLY and NEWKEYS in the clear, then SERVICE_ACCEPT, USERAUTH_SUCCESS and the four above, each with its tag
        // of 16 bytes. AES-GCM leaves the length of a packet to be read.
        Assert.Equal(9, seen.Count);
        Assert.Equal(new byte[] { 20, 31, 21 }, seen.Take(3).Select(static packet => packet[5]).ToArray());
        for (int i = 0; i < seen.Count; i++)
        {
            int tag = i < 3 ? 0 : 16;
            Assert.Equal(4 + BinaryPrimitives.ReadInt32BigEndian(seen[i]) + tag, seen[i].Length);
        }
    }

    // Under each order of encryption and MAC. The server has counted the packet as a good one and goes on.
    [Theory(Timeout = 30_000)]
    [InlineData("aes256-gcm@openssh.com", null)]
    [InlineData("aes256-ctr", "hmac-sha2-256-etm@openssh.com")]
    [InlineData("aes256-ctr", "hmac-sha2-256")]
    public async Task What_a_hook_changes_in_a_packet_is_what_the_client_gets(string cipher, string? mac)
    {
        bool spoils = false;
        var options = new SshServerPeerOptions
        {
            Ciphers = [cipher],
            Macs = mac is null ? null : [mac],
            Sealed = packet =>
            {
                if (Volatile.Read(ref spoils))
                {
                    packet.Span[^1] ^= 1;
                }
            },
        };
        await using var peer = new SshServerPeer(options);
        await using PeerClient client = await LogInAsync(peer, SshAlgorithms.Legacy);
        Volatile.Write(ref spoils, true);
        await peer.SendAsync(new byte[] { 82 }).WaitAsync(Token);

        RemoteProtocolException refused = await Assert.ThrowsAsync<RemoteProtocolException>(client.ReceiveAsync);

        // SSH_DISCONNECT_MAC_ERROR.
        Assert.Equal(5, refused.CodeToSend);
        Assert.False(peer.Completion.IsCompleted);
    }

    // The client's opener refuses it, under each framing of a cipher and in the clear.
    [Theory(Timeout = 30_000)]
    [InlineData("none yet", null)]
    [InlineData("aes256-gcm@openssh.com", null)]
    [InlineData("chacha20-poly1305@openssh.com", null)]
    [InlineData("aes128-ctr", null)]
    [InlineData("aes128-ctr", "hmac-sha1")]
    public async Task An_empty_payload_makes_a_packet_without_one(string cipher, string? mac)
    {
        var options = new SshServerPeerOptions { Ciphers = [cipher], Macs = mac is null ? null : [mac] };
        await using var peer = new SshServerPeer(options);
        await using PeerClient client = await ConnectAsync(peer, mac is null ? SshAlgorithms.Modern : SshAlgorithms.Legacy);
        if (cipher == "none yet")
        {
            _ = await client.ReceiveAsync(20);
        }
        else
        {
            await client.ExchangeAsync();
        }

        await peer.SendAsync(ReadOnlyMemory<byte>.Empty).WaitAsync(Token);
        RemoteProtocolException refused = await Assert.ThrowsAsync<RemoteProtocolException>(client.ReceiveAsync);
        Assert.Contains("no payload", refused.Message, StringComparison.Ordinal);
        Assert.Equal(2, refused.CodeToSend);
    }

    [Fact(Timeout = 30_000)]
    public async Task What_the_client_sent_is_handed_out_once_and_from_the_first_on()
    {
        await using var peer = new SshServerPeer();
        await using PeerClient client = await LogInAsync(peer);
        await client.SendAsync(Global("one", wantsReply: false));
        await client.SendAsync(Global("two", wantsReply: false));

        byte[] init = await peer.ReceivedAsync(20, Token);
        Assert.Equal(20, init[0]);
        Assert.Equal(new byte[] { 21 }, await peer.ReceivedAsync(21, Token));
        Assert.Equal(Global("one", wantsReply: false), await peer.ReceivedAsync(80, Token));
        Assert.Equal(Global("two", wantsReply: false), await peer.ReceivedAsync(80, Token));
        using var cancel = new CancellationTokenSource();
        Task<byte[]> cancelled = peer.ReceivedAsync(80, cancel.Token);
        Task<byte[]> next = peer.ReceivedAsync(80, Token);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
        Assert.False(next.IsCompleted);
        await client.SendAsync(Global("three", wantsReply: false));
        Assert.Equal(Global("three", wantsReply: false), await next);

        // Data is kept apart, and handed out the same way.
        uint channel = await client.OpenAsync(3);
        await client.SendAsync(DataOn(channel, "a"u8));
        await client.SendAsync(Adjust(channel, 5));
        await client.SendAsync(DataOn(channel, "b"u8));
        Assert.Equal(DataOn(channel, "a"u8), await peer.ReceivedAsync(94, Token));
        Assert.Equal(DataOn(channel, "b"u8), await peer.ReceivedAsync(94, Token));
        Assert.Equal(Adjust(channel, 5), await peer.ReceivedAsync(93, Token));

        // Whoever waits when the client has gone learns that nothing comes.
        next = peer.ReceivedAsync(80, Token);
        await client.LeaveAsync();
        await Assert.ThrowsAsync<EndOfStreamException>(() => next);
        await Assert.ThrowsAsync<EndOfStreamException>(() => peer.ReceivedAsync(94, Token));
        Assert.Equal(1, (await peer.ReceivedAsync(1, Token))[0]);
        await peer.Completion.WaitAsync(Token);
    }

    [Fact(Timeout = 30_000)]
    public async Task Of_a_long_transfer_the_first_data_is_kept()
    {
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions { Program = static session => session.Input.CopyToAsync(Stream.Null) }
        );
        await using PeerClient client = await LogInAsync(peer);
        uint channel = await client.OpenAsync(3);
        await client.SendAsync(Request(channel, "shell", wantsReply: false));
        byte[] block = new byte[30_000];
        for (int i = 0; i < 40; i++)
        {
            await client.SendAsync(DataOn(channel, block));
        }

        await client.SendAsync(OnChannel(96, channel));
        _ = await peer.ReceivedAsync(96, Token);
        for (int i = 0; i < 2; i++)
        {
            Assert.Equal(30_009, (await peer.ReceivedAsync(94, Token)).Length);
        }

        await Assert.ThrowsAsync<InvalidOperationException>(() => peer.ReceivedAsync(94, Token));
    }

    [Fact(Timeout = 30_000)]
    public async Task A_server_says_goodbye_and_closes()
    {
        await using var peer = new SshServerPeer();
        await using PeerClient client = await LogInAsync(peer);
        await peer.DisconnectAsync(12, "Too many of you.").WaitAsync(Token);
        byte[] goodbye = Say(
            1,
            w =>
            {
                w.WriteUInt32(12);
                w.WriteText("Too many of you.");
                w.WriteText("");
            }
        );
        Assert.Equal(goodbye, await client.ReceiveAsync());
        await Assert.ThrowsAsync<EndOfStreamException>(client.ReceiveAsync);
        await peer.Completion.WaitAsync(Token);
        await Assert.ThrowsAsync<IOException>(() => peer.SendAsync(new byte[] { 2, 0, 0, 0, 0 }).WaitAsync(Token));
        await Assert.ThrowsAsync<IOException>(() => peer.RekeyAsync().WaitAsync(Token));
    }

    [Theory(Timeout = 30_000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_cut_comes_behind_what_was_sent(bool breaks)
    {
        Exception? error = breaks ? new InvalidDataException("the cable was cut") : null;
        await using var peer = new SshServerPeer();
        await using PeerClient client = await LogInAsync(peer);
        Task rekey = peer.RekeyAsync();
        _ = await client.ReceiveAsync(20);
        await peer.SendAsync(new byte[] { 2, 0, 0, 0, 0 }).WaitAsync(Token);
        peer.Cut(error);

        Assert.Equal(new byte[] { 2, 0, 0, 0, 0 }, await client.ReceiveAsync());
        Exception? end = await Record.ExceptionAsync(client.ReceiveAsync);
        if (breaks)
        {
            Assert.Same(error, end);
        }
        else
        {
            Assert.IsType<EndOfStreamException>(end);
        }

        await peer.Completion.WaitAsync(Token);
        await Assert.ThrowsAsync<IOException>(() => rekey.WaitAsync(Token));
        await Assert.ThrowsAsync<IOException>(() => client.SendAsync(new byte[] { 2, 0, 0, 0, 0 }));
    }

    // A program that works with a channel which its client has closed, or lost, is no error of the server.
    [Theory(Timeout = 30_000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_program_whose_client_has_gone_reads_the_end_and_cannot_write(bool closes)
    {
        var seen = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var options = new SshServerPeerOptions
        {
            Program = async session =>
            {
                int read = await session.Input.ReadAsync(new byte[10]);
                Exception? error = await Record.ExceptionAsync(async () => await session.Output.WriteAsync(new byte[1]));
                seen.SetResult(read == 0 ? error : new InvalidOperationException("the program read something"));
                await session.Output.WriteAsync(new byte[1]);
            },
        };
        await using var peer = new SshServerPeer(options);
        await using PeerClient client = await LogInAsync(peer);
        uint channel = await client.OpenAsync(3);
        await client.SendAsync(Request(channel, "shell", wantsReply: true));
        _ = await client.ReceiveAsync(99);
        if (closes)
        {
            await client.SendAsync(OnChannel(97, channel));
            Assert.Equal(OnChannel(97, 3), await client.ReceiveAsync());
        }
        else
        {
            await client.DisposeAsync();
            await peer.Completion.WaitAsync(Token);
        }

        Assert.IsType<IOException>(await seen.Task.WaitAsync(Token));
        if (closes)
        {
            // The connection goes on.
            _ = await client.OpenAsync(4);
            await client.LeaveAsync();
            await peer.Completion.WaitAsync(Token);
        }
    }

    // A write that waits for a window ends with its token, and with the channel.
    [Theory(Timeout = 30_000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_write_without_a_window_can_be_ended(bool cancels)
    {
        using var cancel = new CancellationTokenSource();
        var seen = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var options = new SshServerPeerOptions
        {
            Program = async session =>
                seen.SetResult(
                    await Record.ExceptionAsync(async () => await session.Output.WriteAsync("abc"u8.ToArray(), cancel.Token))
                ),
        };
        await using var peer = new SshServerPeer(options);
        await using PeerClient client = await LogInAsync(peer);
        uint channel = await client.OpenAsync(3, window: 2);
        await client.SendAsync(Request(channel, "shell", wantsReply: false));
        Assert.Equal(DataOn(3, "ab"u8), await client.ReceiveAsync());
        Assert.False(seen.Task.IsCompleted);
        if (cancels)
        {
            await cancel.CancelAsync();
            Assert.IsAssignableFrom<OperationCanceledException>(await seen.Task.WaitAsync(Token));
        }
        else
        {
            await client.SendAsync(OnChannel(97, channel));
            Assert.IsType<IOException>(await seen.Task.WaitAsync(Token));
        }
    }

    [Theory(Timeout = 30_000)]
    [InlineData("program")]
    [InlineData("hook")]
    [InlineData("packet")]
    [InlineData("answer")]
    [InlineData("program of its own channel")]
    public async Task What_the_tests_own_code_throws_is_the_servers_error(string where)
    {
        var thrown = new FormatException("a mistake in the test");
        bool throwsNow = false;
        var options = new SshServerPeerOptions
        {
            Program = _ => where == "program" ? throw thrown : Task.CompletedTask,
            Outgoing = payload =>
            {
                if (where == "hook" && payload.Span[0] == 99)
                {
                    throw thrown;
                }

                return [payload];
            },
            Sealed = _ =>
            {
                if (Volatile.Read(ref throwsNow))
                {
                    throw thrown;
                }
            },
            GlobalRequest = (_, _) => throw thrown,
        };
        await using var peer = new SshServerPeer(options);
        await using PeerClient client = await LogInAsync(peer);
        uint channel = await client.OpenAsync(3);
        Volatile.Write(ref throwsNow, where == "packet");
        Task<bool>? opening = null;
        if (where == "answer")
        {
            await client.SendAsync(Global("a", wantsReply: false));
        }
        else if (where == "program of its own channel")
        {
            opening = peer.OpenAsync("a", ReadOnlyMemory<byte>.Empty, _ => throw thrown, Token);
            uint number = BinaryPrimitives.ReadUInt32BigEndian((await client.ReceiveAsync(90)).AsSpan(6));
            await client.SendAsync(Confirmation(number, 7));
        }
        else
        {
            await client.SendAsync(Request(channel, "shell", wantsReply: true));
        }

        Assert.Same(thrown, await Record.ExceptionAsync(() => peer.Completion.WaitAsync(Token)));
        if (opening is not null)
        {
            await Assert.ThrowsAsync<IOException>(() => opening.WaitAsync(Token));
        }
    }

    // Each of these a correct client never does. The server ends the connection, says so to the client, and has the breach
    // for its error.
    public static TheoryData<string, int> Breaches =>
        new()
        {
            { "an IGNORE in front of the KEXINIT under strict key exchange", 3 },
            { "an IGNORE inside a strict key exchange", 2 },
            { "a service request before the keys", 2 },
            { "a second KEXINIT", 3 },
            { "a NEWKEYS before the exchange", 3 },
            { "a key exchange message before the KEXINIT", 3 },
            { "a wrong key exchange message", 3 },
            { "a short key exchange value", 3 },
            { "a point off its curve", 3 },
            { "a login before its service", 2 },
            { "another service", 2 },
            { "answers without a question", 2 },
            { "a channel before the login", 2 },
            { "a message of the server", 2 },
            { "a packet of another key", 5 },
            { "a channel that is not open", 2 },
            { "a request inside its own exchange", 2 },
            { "data past the window", 2 },
            { "a packet of data that is too long", 2 },
            { "data behind the EOF", 2 },
            { "a second EOF", 2 },
            { "a message behind the CLOSE", 2 },
            { "a window past its bound", 2 },
            { "a channel that takes no byte", 2 },
            { "a message that goes on", 2 },
        };

    [Theory(Timeout = 30_000)]
    [MemberData(nameof(Breaches))]
    public async Task A_client_that_breaks_the_protocol_is_told_and_cut(string breach, int code)
    {
        var options = new SshServerPeerOptions
        {
            KeyExchanges = breach == "a point off its curve" ? ["ecdh-sha2-nistp256"] : null,
            Ciphers = ["aes256-gcm@openssh.com"],
        };
        await using var peer = new SshServerPeer(options);
        await using PeerClient client = await ConnectAsync(peer);
        await BreakAsync(client, breach);
        await RequireEndAsync(peer, client, code);
    }

    // The same in a finite field. RFC 8268 section 4 has every e refused that is not in 1 < e < p - 1, and RFC 4419 section 3 has
    // an order of its own, in which 30 is the request of the clients before it.
    [Theory(Timeout = 30_000)]
    [InlineData("an e of 0", 3)]
    [InlineData("an e of 1", 3)]
    [InlineData("an e of p - 1", 3)]
    [InlineData("an e of p", 3)]
    [InlineData("an e below 0", 2)]
    [InlineData("an e that goes on", 2)]
    [InlineData("a request for a group where the method has one", 3)]
    [InlineData("the e of a group exchange where the method has a group", 3)]
    [InlineData("an e before the group is named", 3)]
    [InlineData("a request for one size", 3)]
    [InlineData("a second request for a group", 3)]
    [InlineData("a request whose sizes contradict each other", 3)]
    [InlineData("a request that goes on", 2)]
    [InlineData("an e of p - 1 in a group that was named", 3)]
    public async Task A_client_that_breaks_a_finite_field_exchange_is_told_and_cut(string breach, int code)
    {
        const string Fixed = "diffie-hellman-group14-sha256";
        const string Named = "diffie-hellman-group-exchange-sha256";
        BigInteger prime = FiniteFieldServer.Number(DiffieHellmanGroup.Group14.Modulus);
        byte[] request = [34, 0, 0, 8, 0, 0, 0, 12, 0, 0, 0, 32, 0];
        byte[] negative = [30, 0, 0, 0, 1, 0x80];
        byte[] oneSize = [30, 0, 0, 8, 0];
        byte[] contradiction = [34, 0, 0, 16, 0, 0, 0, 12, 0, 0, 0, 32, 0];
        (string Exchange, byte[][] Messages) row = breach switch
        {
            "an e of 0" => (Fixed, [Value(30, 0)]),
            "an e of 1" => (Fixed, [Value(30, 1)]),
            "an e of p - 1" => (Fixed, [Value(30, prime - 1)]),
            "an e of p" => (Fixed, [Value(30, prime)]),
            "an e below 0" => (Fixed, [negative]),
            "an e that goes on" => (Fixed, [WithMore(Value(30, 4))]),
            "a request for a group where the method has one" => (Fixed, [request]),
            "the e of a group exchange where the method has a group" => (Fixed, [Value(32, 4)]),
            "an e before the group is named" => (Named, [Value(32, 4)]),
            "a request for one size" => (Named, [oneSize]),
            "a second request for a group" => (Named, [request, request]),
            "a request whose sizes contradict each other" => (Named, [contradiction]),
            "a request that goes on" => (Named, [WithMore(request)]),
            "an e of p - 1 in a group that was named" => (Named, [request, Value(32, prime - 1)]),
            _ => throw new ArgumentException($"There is no breach '{breach}'.", nameof(breach)),
        };
        await using var peer = new SshServerPeer(new SshServerPeerOptions { KeyExchanges = [row.Exchange] });
        await using PeerClient client = await ConnectAsync(peer, SshAlgorithms.Legacy);
        await client.SendAsync(KexInit.Create(client.Lists).Payload.ToArray());
        foreach (byte[] message in row.Messages)
        {
            await client.SendAsync(message);
        }

        await RequireEndAsync(peer, client, code);

        static byte[] Value(byte number, BigInteger value) => [number, .. FiniteFieldServer.Mpint(value)];

        static byte[] WithMore(byte[] message) => [.. message, 0];
    }

    private static async Task RequireEndAsync(SshServerPeer peer, PeerClient client, int code)
    {
        byte[] goodbye;
        do
        {
            goodbye = await client.ReceiveAsync();
        } while (goodbye[0] != 1);
        Assert.Equal(code, BinaryPrimitives.ReadInt32BigEndian(goodbye.AsSpan(1)));
        await Assert.ThrowsAsync<EndOfStreamException>(client.ReceiveAsync);
        RemoteProtocolException error = await Assert.ThrowsAsync<RemoteProtocolException>(() => peer.Completion.WaitAsync(Token));
        Assert.Equal(code, error.CodeToSend);
    }

    private static async Task BreakAsync(PeerClient client, string breach)
    {
        byte[] ignore = [2, 0, 0, 0, 0];
        byte[] init = KexInit.Create(client.Lists).Payload.ToArray();
        switch (breach)
        {
            case "an IGNORE in front of the KEXINIT under strict key exchange":
                await client.SendAsync(ignore);
                await client.SendAsync(init);
                return;
            case "an IGNORE inside a strict key exchange":
                await client.SendAsync(init);
                await client.SendAsync(ignore);
                return;
            case "a service request before the keys":
                await client.SendAsync(Say(5, w => w.WriteText("ssh-userauth")));
                return;
            case "a second KEXINIT":
                await client.SendAsync(init);
                await client.SendAsync(init);
                return;
            case "a NEWKEYS before the exchange":
                await client.SendAsync(init);
                await client.SendAsync([21]);
                return;
            case "a key exchange message before the KEXINIT":
                await client.SendAsync(Say(30, w => w.WriteString(new byte[32])));
                return;
            case "a wrong key exchange message":
                await client.SendAsync(init);
                await client.SendAsync(Say(32, w => w.WriteString(new byte[32])));
                return;
            case "a short key exchange value":
                await client.SendAsync(init);
                await client.SendAsync(Say(30, w => w.WriteString(new byte[31])));
                return;
            case "a point off its curve":
                byte[] point = new byte[65];
                point[0] = 4;
                point[64] = 1;
                await client.SendAsync(init);
                await client.SendAsync(Say(30, w => w.WriteString(point)));
                return;
        }

        await client.ExchangeAsync();
        switch (breach)
        {
            case "a login before its service":
                await client.SendAsync(Login("none"));
                return;
            case "another service":
                await client.SendAsync(Say(5, w => w.WriteText("ssh-connection")));
                return;
            case "answers without a question":
                await client.AskForServiceAsync();
                await client.SendAsync(Answers("password"));
                return;
            case "a channel before the login":
                await client.SendAsync(Open(3, "session"));
                return;
            case "a message of the server":
                await client.SendAsync([52]);
                return;
            case "a packet of another key":
                // Of 32 bytes, with a tag of 16.
                byte[] packet = new byte[52];
                packet[3] = 32;
                await client.SendRawAsync(packet);
                return;
        }

        await client.LogInAsync();
        uint channel = await client.OpenAsync(3);
        switch (breach)
        {
            case "a channel that is not open":
                await client.SendAsync(DataOn(3, "a"u8));
                return;
            case "a request inside its own exchange":
                await client.SendAsync(KexInit.Create(client.Lists.ForRekey()).Payload.ToArray());
                await client.SendAsync(Request(channel, "shell", wantsReply: false));
                return;
            case "data past the window":
                byte[] block = new byte[32 * Kilobyte];
                for (int i = 0; i < 65; i++)
                {
                    await client.SendAsync(DataOn(channel, block));
                }

                return;
            case "a packet of data that is too long":
                await client.SendAsync(DataOn(channel, new byte[(32 * Kilobyte) + 1]));
                return;
            case "data behind the EOF":
                await client.SendAsync(OnChannel(96, channel));
                await client.SendAsync(DataOn(channel, "a"u8));
                return;
            case "a second EOF":
                await client.SendAsync(OnChannel(96, channel));
                await client.SendAsync(OnChannel(96, channel));
                return;
            case "a message behind the CLOSE":
                await client.SendAsync(OnChannel(97, channel));
                await client.SendAsync(Adjust(channel, 1));
                return;
            case "a window past its bound":
                await client.SendAsync(Adjust(channel, uint.MaxValue));
                return;
            case "a channel that takes no byte":
                await client.SendAsync(Open(4, "session", maxPacket: 0));
                return;
            case "a message that goes on":
                await client.SendAsync([.. OnChannel(96, channel), 0]);
                return;
            default:
                throw new ArgumentException($"There is no breach '{breach}'.", nameof(breach));
        }
    }

    // RFC 4253 section 11.4. A number of the client's side that the server does not know is no breach.
    [Fact(Timeout = 30_000)]
    public async Task An_unknown_number_is_answered_with_that_of_its_packet()
    {
        await using var peer = new SshServerPeer(new SshServerPeerOptions { Markers = ["kex-strict-s"] });
        await using PeerClient client = await LogInAsync(peer);

        // Under strict key exchange the numbers began again behind NEWKEYS: SERVICE_REQUEST was 0 and the login 1.
        await client.SendAsync([200, 1, 2, 3]);
        Assert.Equal(new byte[] { 3, 0, 0, 0, 2 }, await client.ReceiveAsync());
        await client.SendAsync([193, 0, 0, 0, 0]);
        await client.SendAsync([192, 0, 0, 0, 0]);
        Assert.Equal(new byte[] { 3, 0, 0, 0, 4 }, await client.ReceiveAsync());
    }

    // A client that refuses the host key says so and goes, and the server may be writing at that moment. The hook stands for the
    // moment before a write: what the client has sent by then is received, although the write fails.
    [Fact(Timeout = 30_000)]
    public async Task What_a_client_said_before_it_went_is_received_when_a_write_fails()
    {
        Stream? wire = null;
        var options = new SshServerPeerOptions
        {
            Sealed = packet =>
            {
                Assert.Equal(20, packet.Span[PacketSealer.PayloadOffset]);

                // Without a cipher: the length, the padding's length, the payload and the padding.
                byte[] goodbye = [0, 0, 0, 20, 6, 1, 0, 0, 0, 9, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
                ValueTask writing = wire!.WriteAsync(goodbye);
                Assert.True(writing.IsCompletedSuccessfully);
                wire.Dispose();
            },
        };
        await using var peer = new SshServerPeer(options);
        wire = peer.Wire.First;
        Task serving = peer.ServeAsync(peer.Wire.Second, Token);
        await wire.WriteAsync(Encoding.ASCII.GetBytes(PeerClient.ClientLine + "\r\n"), Token);

        byte[] received = await peer.ReceivedAsync(SshMessage.Disconnect, Token);

        Assert.Equal(new byte[] { 1, 0, 0, 0, 9, 0, 0, 0, 0, 0, 0, 0, 0 }, received);
        await serving;
    }

    // The wire holds 256 KiB, and the server had room for 64 KiB more, of which it looks at nothing.
    [Fact(Timeout = 30_000)]
    public async Task A_server_that_does_not_read_fills_the_wire()
    {
        await using var peer = new SshServerPeer();
        await using PeerClient client = await LogInAsync(peer);
        peer.PauseReading();
        byte[] ignore = Say(2, w => w.WriteString(new byte[30_000]));
        Task<byte[]> first = peer.ReceivedAsync(2, Token);
        Task writing = WriteAllAsync();
        for (int i = 0; i < 100; i++)
        {
            await Task.Yield();
        }

        Assert.False(first.IsCompleted);
        Assert.False(writing.IsCompleted);
        peer.ResumeReading();
        await writing.WaitAsync(Token);
        Assert.Equal(ignore, await first);
        for (int i = 1; i < 12; i++)
        {
            Assert.Equal(ignore, await peer.ReceivedAsync(2, Token));
        }

        async Task WriteAllAsync()
        {
            for (int i = 0; i < 12; i++)
            {
                await client.SendAsync(ignore);
            }
        }
    }

    [Fact(Timeout = 30_000)]
    public async Task A_server_can_be_given_its_stream()
    {
        var wire = new MemoryDuplex(capacity: 100);
        await using var peer = new SshServerPeer();
        Task serving = peer.ServeAsync(wire.Second, Token);
        await using var client = new PeerClient(wire.First);
        await client.SayIdentificationAsync();
        await client.ReadIdentificationAsync();
        await client.ExchangeAsync();
        await client.LogInAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => peer.ServeAsync(peer.Wire.Second, Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => ReachAsync(peer.Route));
        Assert.False(serving.IsCompleted);
        await client.LeaveAsync();
        await serving.WaitAsync(Token);
        await Assert.ThrowsAsync<EndOfStreamException>(client.ReceiveAsync);
    }

    [Fact(Timeout = 30_000)]
    public async Task Serving_ends_with_its_token()
    {
        var wire = new MemoryDuplex();
        await using var peer = new SshServerPeer();
        using var cancel = new CancellationTokenSource();
        Task serving = peer.ServeAsync(wire.Second, cancel.Token);
        await cancel.CancelAsync();
        OperationCanceledException cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            serving.WaitAsync(Token)
        );
        Assert.Equal(cancel.Token, cancelled.CancellationToken);
        await peer.Completion.WaitAsync(Token);
    }

    // The client's end is Wire.First, and the route says that it connects.
    [Fact(Timeout = 30_000)]
    public async Task The_route_hands_out_the_clients_end_once()
    {
        var phases = new List<RemoteProgress>();
        var target = new RemoteEndpoint("wherever.test", 2222);
        await using var peer = new SshServerPeer();
        var request = new ConnectionRequest(target) { Progress = new Phases(phases) };
        Assert.Same(peer.Wire.First, await peer.Route.OpenAsync(request, Token));
        Assert.Equal(new RemoteProgress(RemotePhase.Connecting, target), Assert.Single(phases));
        await Assert.ThrowsAsync<InvalidOperationException>(() => peer.Route.OpenAsync(request, Token));

        await using var other = new SshServerPeer();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            other.Route.OpenAsync(request, new CancellationToken(canceled: true))
        );
        await other.DisposeAsync();
        await other.Completion.WaitAsync(Token);
        await Assert.ThrowsAsync<InvalidOperationException>(() => other.Route.OpenAsync(request, Token));
    }

    private sealed class Phases(List<RemoteProgress> seen) : IProgress<RemoteProgress>
    {
        public void Report(RemoteProgress value) => seen.Add(value);
    }
}

// The client of these tests. It does what a test says, one packet at a time, and checks what a server has to prove. Its
// packets, its half of each key exchange and its derivation are the module's; the server has only the first and the last in
// common with it.
internal sealed class PeerClient(Stream stream) : IAsyncDisposable
{
    // How it introduces itself, without the end of the line.
    public const string ClientLine = "SSH-2.0-Tester_1";

    private readonly PacketSealer _sealer = new();
    private readonly PacketOpener _opener = new(RemoteLimits.Default);

    // No server of these tests sends a longer packet than half of this.
    private readonly byte[] _buffer = new byte[64 * 1024];
    private int _start;
    private int _end;

    // Two empty strings: a language and the ways to ask.
    public static Action<WireBuffer> Interactive { get; } =
        static w =>
        {
            w.WriteText("");
            w.WriteText("");
        };

    // What the client offers, with the markers of its first KEXINIT.
    public KexLists Lists { get; set; } = KexLists.Offer(SshAlgorithms.Modern, [], ChaChaPlace.AsListed);

    // A packet that goes along with the next KEXINIT, as a guess.
    public byte[]? Guess { get; set; }

    // The numbers that ReceiveAsync(number) passes over, and how many it did.
    public Func<byte, bool> Passes { get; set; } = static _ => false;

    public int Passed { get; private set; }

    public int DroppedGuesses { get; private set; }

    public List<string> LinesBefore { get; } = [];

    public string ServerLine { get; private set; } = "";

    // Of the first exchange.
    public byte[] SessionId { get; private set; } = [];

    public bool IsStrict { get; private set; }

    // Of the last one.
    public KexAgreement? Agreement { get; private set; }

    public SshPublicKey? HostKey { get; private set; }

    // The algorithm that the signature names.
    public string SignatureName { get; private set; } = "";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static async Task<Stream> ReachAsync(ConnectionRoute route) =>
        await route.OpenAsync(new ConnectionRequest(new RemoteEndpoint("peer.test", 22)), Token);

    // Both sides have said who they are. The client offers what the policy has, which is Modern's when there is none.
    public static async Task<PeerClient> ConnectAsync(SshServerPeer peer, SshAlgorithms? policy = null)
    {
        var client = new PeerClient(await ReachAsync(peer.Route));
        if (policy is not null)
        {
            client.Lists = KexLists.Offer(policy, [], ChaChaPlace.AsListed);
        }

        await client.SayIdentificationAsync();
        await client.ReadIdentificationAsync();
        return client;
    }

    public static async Task<PeerClient> LogInAsync(SshServerPeer peer, SshAlgorithms? policy = null)
    {
        PeerClient client = await ConnectAsync(peer, policy);
        await client.ExchangeAsync();
        await client.LogInAsync();
        return client;
    }

    public static byte[] Say(byte number, Action<WireBuffer> fields)
    {
        using var message = new WireBuffer();
        message.WriteByte(number);
        fields(message);
        return message.Span.ToArray();
    }

    // Bytes as a string of the protocol.
    public static byte[] Field(ReadOnlySpan<byte> value)
    {
        using var field = new WireBuffer();
        field.WriteString(value);
        return field.Span.ToArray();
    }

    public static byte[] Login(
        string method,
        Action<WireBuffer>? fields = null,
        string user = "user",
        string service = "ssh-connection"
    ) =>
        Say(
            50,
            w =>
            {
                w.WriteText(user);
                w.WriteText(service);
                w.WriteText(method);
                fields?.Invoke(w);
            }
        );

    public static Action<WireBuffer> Password(string password) =>
        w =>
        {
            w.WriteBoolean(false);
            w.WriteText(password);
        };

    // Up to the signature, which a signed request has behind this.
    public static Action<WireBuffer> Key(SshPrivateKey key, string algorithm, bool isSigned) =>
        w =>
        {
            w.WriteBoolean(isSigned);
            w.WriteText(algorithm);
            w.WriteString(key.PublicKey.Blob.Span);
        };

    public static byte[] Answers(params string[] answers) =>
        Say(
            61,
            w =>
            {
                w.WriteUInt32((uint)answers.Length);
                foreach (string answer in answers)
                {
                    w.WriteText(answer);
                }
            }
        );

    public static byte[] Global(string name, bool wantsReply) =>
        Say(
            80,
            w =>
            {
                w.WriteText(name);
                w.WriteBoolean(wantsReply);
            }
        );

    public static byte[] Open(
        uint id,
        string type,
        uint window = 2 * 1024 * 1024,
        uint maxPacket = 32 * 1024,
        Action<WireBuffer>? fields = null
    ) =>
        Say(
            90,
            w =>
            {
                w.WriteText(type);
                w.WriteUInt32(id);
                w.WriteUInt32(window);
                w.WriteUInt32(maxPacket);
                fields?.Invoke(w);
            }
        );

    // The client takes the channel that the server calls `number`, and calls it `id`.
    public static byte[] Confirmation(uint number, uint id, uint window = 2 * 1024 * 1024, uint maxPacket = 32 * 1024) =>
        Say(
            91,
            w =>
            {
                w.WriteUInt32(number);
                w.WriteUInt32(id);
                w.WriteUInt32(window);
                w.WriteUInt32(maxPacket);
            }
        );

    // Where a tcpip-forward wants the server to listen.
    public static byte[] Listening(string address, uint port)
    {
        using var fields = new WireBuffer();
        fields.WriteText(address);
        fields.WriteUInt32(port);
        return fields.Span.ToArray();
    }

    // What a direct-tcpip channel leads to, and where it comes from.
    public static Action<WireBuffer> TargetOf(string host, uint port) =>
        w =>
        {
            w.WriteText(host);
            w.WriteUInt32(port);
            w.WriteText("127.0.0.1");
            w.WriteUInt32(65_535);
        };

    public static byte[] Request(uint channel, string type, bool wantsReply, Action<WireBuffer>? fields = null) =>
        Say(
            98,
            w =>
            {
                w.WriteUInt32(channel);
                w.WriteText(type);
                w.WriteBoolean(wantsReply);
                fields?.Invoke(w);
            }
        );

    public static Action<WireBuffer> PtyOf(string type, uint columns, uint rows, uint width, uint height) =>
        w =>
        {
            w.WriteText(type);
            SizeOf(columns, rows, width, height)(w);
            w.WriteString([42, 0, 0, 0, 1, 0]);
        };

    public static Action<WireBuffer> SizeOf(uint columns, uint rows, uint width, uint height) =>
        w =>
        {
            w.WriteUInt32(columns);
            w.WriteUInt32(rows);
            w.WriteUInt32(width);
            w.WriteUInt32(height);
        };

    public static Action<WireBuffer> Variable(string name, string value) =>
        w =>
        {
            w.WriteText(name);
            w.WriteText(value);
        };

    public static byte[] DataOn(uint channel, ReadOnlySpan<byte> data) => [.. OnChannel(94, channel), .. Field(data)];

    public static byte[] Adjust(uint channel, uint count)
    {
        byte[] payload = [.. OnChannel(93, channel), 0, 0, 0, 0];
        BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(5), count);
        return payload;
    }

    // A message that is a number and a channel.
    public static byte[] OnChannel(byte number, uint channel)
    {
        byte[] payload = new byte[5];
        payload[0] = number;
        BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(1), channel);
        return payload;
    }

    public async Task SayIdentificationAsync() => await stream.WriteAsync(Encoding.ASCII.GetBytes(ClientLine + "\r\n"), Token);

    // Lines end in CR LF, and the first that starts with SSH- is the server's name (RFC 4253 section 4.2).
    public async Task ReadIdentificationAsync()
    {
        while (true)
        {
            int length = _buffer.AsSpan(_start, _end - _start).IndexOf("\r\n"u8);
            if (length < 0)
            {
                await ReadMoreAsync();
                continue;
            }

            string line = Encoding.UTF8.GetString(_buffer.AsSpan(_start, length));
            _start += length + 2;
            if (line.StartsWith("SSH-", StringComparison.Ordinal))
            {
                ServerLine = line;
                return;
            }

            LinesBefore.Add(line);
        }
    }

    public async Task SendAsync(byte[] payload)
    {
        byte[] packet = new byte[payload.Length + PacketSealer.MaxOverhead];
        payload.CopyTo(packet, PacketSealer.PayloadOffset);
        int size = _sealer.Seal(packet, payload.Length);
        await SendRawAsync(packet[..size]);
    }

    public async Task SendRawAsync(byte[] packet) => await stream.WriteAsync(packet, Token);

    public async Task<byte[]> ReceiveAsync()
    {
        while (true)
        {
            if (TryOpen() is { } payload)
            {
                return payload;
            }

            await ReadMoreAsync();
        }
    }

    // The next payload has this number.
    public async Task<byte[]> ReceiveAsync(byte number)
    {
        while (true)
        {
            byte[] payload = await ReceiveAsync();
            if (payload[0] != number && Passes(payload[0]))
            {
                Passed++;
                continue;
            }

            Assert.True(
                payload[0] == number,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"expected message {number}, not {payload[0]}: {Encoding.UTF8.GetString(payload)}"
                )
            );
            return payload;
        }
    }

    // Answers a KEXINIT of the server that comes next.
    public async Task AnswerExchangeAsync() => await ExchangeAsync(KexInit.Read(await ReceiveAsync(20), RemoteLimits.Default));

    // One whole key exchange, with the server's KEXINIT if it has been received.
    public async Task ExchangeAsync(KexInit? theirs = null)
    {
        bool isFirst = SessionId.Length == 0;
        KexInit own = KexInit.Create(isFirst ? Lists : Lists.ForRekey(), Guess is not null);
        await SendAsync(own.Payload.ToArray());
        if (Guess is not null)
        {
            await SendAsync(Guess);
            Guess = null;
        }

        theirs ??= KexInit.Read(await ReceiveAsync(20), RemoteLimits.Default);
        Agreement = KexNegotiation.Negotiate(own.Lists, theirs.Lists);
        IsStrict = isFirst ? KexNegotiation.IsStrict(own.Lists, theirs.Lists) : IsStrict;
        using KeyExchangeMethod method = KeyExchangeMethod.Create(Agreement.KeyExchange);
        using var message = new WireBuffer();
        method.Start(message);
        await SendAsync(message.Span.ToArray());
        message.Reset();
        if (theirs.FirstPacketFollows && Agreement.GuessIsWrong)
        {
            _ = await ReceiveAsync(31);
            DroppedGuesses++;
        }

        if (!method.Receive(await ReceiveAsync(31), message, null))
        {
            // The server has named a group, and gets the client's value in it.
            await SendAsync(message.Span.ToArray());
            message.Reset();
            Assert.True(method.Receive(await ReceiveAsync(33), message, null));
        }

        byte[] hash = ExchangeHash.Compute(
            method.Hash,
            Encoding.ASCII.GetBytes(ClientLine),
            Encoding.UTF8.GetBytes(ServerLine),
            own.Payload.Span,
            theirs.Payload.Span,
            method.HostKey.Span,
            method.HashFields,
            method.Secret
        );
        SessionId = isFirst ? hash : SessionId;
        HostKey = SshPublicKey.FromBlob(method.HostKey.Span);
        SignatureName = NameIn(method.Signature.Span);
        Assert.True(SshSignatureAlgorithms.TryParse(SignatureName, out SshSignatureAlgorithm algorithm));
        Assert.True(HostKey.Verify(algorithm, hash, method.Signature.Span), "the server's signature does not hold");

        Assert.Equal(new byte[] { 21 }, await ReceiveAsync(21));
        _opener.ChangeKeys(CipherOf(method, hash, toServer: false), IsStrict);
        await SendAsync([21]);
        _sealer.ChangeKeys(CipherOf(method, hash, toServer: true), IsStrict);
    }

    public async Task AskForServiceAsync()
    {
        byte[] service = Field("ssh-userauth"u8);
        await SendAsync([5, .. service]);
        byte[] accepted = [6, .. service];
        Assert.Equal(accepted, await ReceiveAsync());
    }

    public async Task LogInAsync()
    {
        await AskForServiceAsync();
        await SendAsync(Login("password", Password("password")));
        Assert.Equal(new byte[] { 52 }, await ReceiveAsync());
    }

    // Opens a session that the client calls `id` and returns the server's number for it.
    public async Task<uint> OpenAsync(uint id, uint window = 2 * 1024 * 1024, uint maxPacket = 32 * 1024)
    {
        await SendAsync(Open(id, "session", window, maxPacket));
        byte[] confirmation = await ReceiveAsync(91);
        uint channel = BinaryPrimitives.ReadUInt32BigEndian(confirmation.AsSpan(5));
        byte[] expected = [.. OnChannel(91, id), .. confirmation[5..9], 0, 32, 0, 0, 0, 0, 128, 0];
        Assert.Equal(expected, confirmation);
        Assert.NotEqual(id, channel);
        return channel;
    }

    // Says goodbye, as a client does that has nothing more to do (RFC 4253 section 11.1, reason 11).
    public async Task LeaveAsync() =>
        await SendAsync(
            Say(
                1,
                w =>
                {
                    w.WriteUInt32(11);
                    w.WriteText("");
                    w.WriteText("");
                }
            )
        );

    // For a test that goes on by itself. Nothing that was received is left over.
    public (Stream Stream, PacketSealer Sealer, PacketOpener Opener) TakeApart()
    {
        Assert.Equal(_start, _end);
        return (stream, _sealer, _opener);
    }

    public async ValueTask DisposeAsync()
    {
        await stream.DisposeAsync();
        _sealer.Dispose();
        _opener.Dispose();
    }

    private static string NameIn(ReadOnlySpan<byte> signature) => new WireReader(signature, "The signature").ReadText();

    private PacketCipher CipherOf(KeyExchangeMethod method, byte[] hash, bool toServer) =>
        KeyDerivation.CreateCipher(Agreement!, toServer, method.Hash, method.Secret, hash, SessionId);

    private byte[]? TryOpen()
    {
        if (!_opener.TryOpen(_buffer.AsSpan(_start, _end - _start), out ReadOnlySpan<byte> payload, out int size))
        {
            return null;
        }

        _start += size;
        return payload.ToArray();
    }

    private async Task ReadMoreAsync()
    {
        _buffer.AsSpan(_start, _end - _start).CopyTo(_buffer);
        _end -= _start;
        _start = 0;
        int read = await stream.ReadAsync(_buffer.AsMemory(_end), Token);
        if (read == 0)
        {
            throw new EndOfStreamException("The server has ended the connection.");
        }

        _end += read;
    }
}

[Collection(PeerAllocationsDefinition.Name)]
public sealed class SshServerPeerAllocationTests(ITestOutputHelper output)
{
    // The client here seals and opens in buffers of its own, in one method, so that what is counted is the server's.
    [Theory(Timeout = 60_000)]
    [InlineData("aes256-gcm@openssh.com")]
    [InlineData("chacha20-poly1305@openssh.com")]
    [InlineData("aes256-ctr")]
    public async Task An_echo_allocates_nothing(string cipher)
    {
        const int Rounds = 200;
        CancellationToken token = TestContext.Current.CancellationToken;
        await using var peer = new SshServerPeer(new SshServerPeerOptions { Ciphers = [cipher] });
        await using PeerClient client = await PeerClient.LogInAsync(peer);
        uint channel = await client.OpenAsync(3);
        await client.SendAsync(PeerClient.Request(channel, "shell", wantsReply: false));
        (Stream stream, PacketSealer sealer, PacketOpener opener) = client.TakeApart();
        byte[] key = PeerClient.DataOn(channel, "x"u8);
        byte[] echo = PeerClient.DataOn(3, "x"u8);
        byte[] outgoing = new byte[key.Length + PacketSealer.MaxOverhead];
        byte[] incoming = new byte[1024];
        int wrong = 0;
        long best = long.MaxValue;
        for (int run = 0; run <= 5; run++)
        {
            long before = GC.GetTotalAllocatedBytes(precise: true);
            for (int round = 0; round < Rounds; round++)
            {
                key.CopyTo(outgoing, PacketSealer.PayloadOffset);
                int size = sealer.Seal(outgoing, key.Length);
                await stream.WriteAsync(outgoing.AsMemory(0, size), token);
                int filled = 0;
                while (!IsEcho(opener, incoming.AsSpan(0, filled), echo, ref wrong))
                {
                    int read = await stream.ReadAsync(incoming.AsMemory(filled), token);
                    Assert.True(read > 0, "The server has ended the connection.");
                    filled += read;
                }
            }

            // The first run warms up.
            long allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
            best = run == 0 ? best : Math.Min(best, allocated);
        }

        Assert.Equal(0, wrong);
        output.WriteLine($"{cipher}, best of five: {best} bytes");
        if (!RuntimeFeature.IsDynamicCodeSupported)
        {
            Assert.Equal(0, best);
        }
    }

    // Whether the packet has arrived. The server sends one for each that it gets, so nothing stands behind it.
    private static bool IsEcho(PacketOpener opener, Span<byte> received, byte[] expected, ref int wrong)
    {
        if (!opener.TryOpen(received, out ReadOnlySpan<byte> payload, out int size))
        {
            return false;
        }

        if (size != received.Length || !payload.SequenceEqual(expected))
        {
            wrong++;
        }

        return true;
    }
}
