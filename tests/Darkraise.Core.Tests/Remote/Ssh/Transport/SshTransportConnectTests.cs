using System.Text;
using System.Text.Json;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Ssh.Transport;

// What happens on the way to a connection: who speaks first, whom the connect asks, and how it ends when it does not succeed.
public sealed class SshTransportConnectTests
{
    private const string ChaCha = "chacha20-poly1305@openssh.com";
    private const string Gcm = "aes256-gcm@openssh.com";

    private static readonly SshAlgorithms WithoutAesInstructions = TransportRun.Policy with
    {
        Ciphers = SshAlgorithms.CiphersFor(hasAesInstructions: false),
    };

    private readonly ManualClock _clock = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // Neither the identification nor the KEXINIT waits for what the server has to say in the same step. The KEXINIT does where
    // ChaCha20 leads and the server may have no strict key exchange, but not when there is nothing else to offer.
    [Theory(Timeout = 30_000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task This_side_speaks_without_waiting(bool hasChaChaAlone)
    {
        SshCipherAlgorithm[] ciphers = hasChaChaAlone
            ? [SshCipherAlgorithm.ChaCha20Poly1305]
            : [SshCipherAlgorithm.Aes256Gcm, SshCipherAlgorithm.ChaCha20Poly1305];
        var wire = new MemoryDuplex();
        await using var run = new TransportRun(_clock) { Algorithms = TransportRun.Policy with { Ciphers = ciphers } };
        Task<SshTransport> connect = run.ConnectAsync(wire.First);

        byte[] received = new byte[8192];
        int length = 0;
        while (received.AsSpan(0, length).IndexOf((byte)'\n') < 0)
        {
            length += await wire.Second.ReadAsync(received.AsMemory(length), Token);
        }

        Assert.Equal(SshIdentification.Client + "\r\n", Encoding.ASCII.GetString(received, 0, length));

        await wire.Second.WriteAsync("SSH-2.0-Silent\n"u8.ToArray(), Token);
        List<byte[]> payloads;
        while ((payloads = TransportMessage.InTheClear(received[..length])).Count == 0)
        {
            length += await wire.Second.ReadAsync(received.AsMemory(length), Token);
        }

        KexInit offer = KexInit.Read(payloads[0], RemoteLimits.Default);
        Assert.Equal(ciphers.Select(static cipher => SshAlgorithms.NameOf(cipher)), offer.Lists.CiphersToServer);
        wire.Second.EndWriting();
        await Assert.ThrowsAsync<RemoteConnectionException>(() => connect);
    }

    // Before a server has said what it is, its last line is where it says why it refuses: "Not allowed at this time" is what
    // OpenSSH answers to an address that has failed too often.
    [Theory(Timeout = 30_000)]
    [InlineData("Not allowed at this time\r\n", "Its last line was \"Not allowed at this time\".")]
    [InlineData("one\r\ntoo many connections", "Its last line was \"too many connections\".")]
    [InlineData("\u001b[2J\u202e\r\n", "Its last line was \"\\u001B[2J\\u202E\".")]
    [InlineData("", "closed the connection before it identified itself.")]
    public async Task A_server_that_hangs_up_before_it_identifies_itself_is_quoted(string sent, string end)
    {
        var wire = new MemoryDuplex();
        await wire.Second.WriteAsync(Encoding.UTF8.GetBytes(sent), Token);
        wire.Second.EndWriting();
        await using var run = new TransportRun(_clock);

        RemoteConnectionException lost = await Assert.ThrowsAsync<RemoteConnectionException>(() => run.ConnectAsync(wire.First));

        Assert.EndsWith(end, lost.Message, StringComparison.Ordinal);
        Assert.True(lost.IsTransient);
        Assert.Equal(RemotePhase.Identification, lost.Phase);
        Assert.Equal(TransportRun.Endpoint, lost.Endpoint);
        Assert.Null(lost.DisconnectCode);
    }

    // On a processor without AES instructions ChaCha20 comes first. A server that has no strict key exchange must not get it.
    [Theory(Timeout = 30_000)]
    [InlineData(true, ChaCha)]
    [InlineData(false, Gcm)]
    public async Task Where_ChaCha20_leads_the_offer_depends_on_what_the_server_has(bool isStrict, string agreed)
    {
        var server = new SshServerPeerOptions { Time = _clock, Markers = isStrict ? [KexLists.StrictServer] : [] };
        await using var run = new TransportRun(_clock, server) { Algorithms = WithoutAesInstructions };

        SshTransport transport = await run.ConnectAsync();

        Assert.Equal(agreed, SshAlgorithms.NameOf(transport.Info.Agreement.CipherToServer));
        KexInit offer = KexInit.Read(await run.Peer.ReceivedAsync(SshMessage.KexInit, Token), RemoteLimits.Default);
        Assert.Equal(isStrict, offer.Lists.CiphersToServer.Contains(ChaCha));
        await run.LogInAsync();
        await run.EndAsync();
    }

    // The server's KEXINIT comes 600 ms after this side's identification, as over a slow line, and this side waits for 500 of
    // them. Then it has to offer something that both an old server and a small one can take.
    [Theory(Timeout = 30_000)]
    [InlineData("openssh-8.9", Gcm)]
    [InlineData("dropbear-2026.94", ChaCha)]
    public async Task A_server_that_says_nothing_in_time_is_offered_what_it_can_take(string server, string agreed)
    {
        await using var run = new TransportRun(_clock, RecordedServer(server, _clock, TimeSpan.FromMilliseconds(600)))
        {
            Algorithms = WithoutAesInstructions,
        };
        Task<SshTransport> connect = run.ConnectAsync();

        // The deadline's timer, that of the server's delay, and that of the wait for it.
        await TransportRun.UntilAsync(() => _clock.Armed >= 3);
        _clock.Advance(TimeSpan.FromMilliseconds(499));
        Assert.Single(run.Wire.Writes);
        _clock.Advance(TimeSpan.FromMilliseconds(1));
        await TransportRun.UntilAsync(() => run.Wire.Writes.Length == 2);
        _clock.Advance(TimeSpan.FromMilliseconds(100));
        SshTransport transport = await connect;

        Assert.Equal(agreed, SshAlgorithms.NameOf(transport.Info.Agreement.CipherToServer));
        Assert.Equal(server != "openssh-8.9", transport.Info.StrictKeyExchange);
        await run.LogInAsync();
        await run.EndAsync();
    }

    // A server with several keys shows the one that is known, because its type is asked for first.
    [Fact(Timeout = 30_000)]
    public async Task The_types_of_the_known_keys_are_asked_for_first()
    {
        var verifier = new TransportVerifier { KeyTypes = static _ => ValueTask.FromResult<IReadOnlyList<string>>(["ssh-rsa"]) };
        var server = new SshServerPeerOptions { Time = _clock, HostKeys = [PeerKeys.Ed25519Host, PeerKeys.RsaHost] };
        await using var run = new TransportRun(_clock, server) { Verifier = verifier };

        SshTransport transport = await run.ConnectAsync();

        Assert.Equal(PeerKeys.RsaHost.PublicKey, transport.Info.HostKey);
        await run.EndAsync();
    }

    // Each row stops a server at another point. The timeout names what the connect was waiting for there and the server itself,
    // not the proxy on the way to it, and the stream is closed.
    [Theory(Timeout = 30_000)]
    [InlineData(RemotePhase.Identification)]
    [InlineData(RemotePhase.KeyExchange)]
    public async Task A_silent_server_is_a_timeout_that_names_the_phase(RemotePhase phase)
    {
        var wire = new MemoryDuplex();
        var watched = new WatchedStream(wire.First);
        await using var run = new TransportRun(_clock);
        Task<SshTransport> connect = run.ConnectAsync(watched);
        if (phase == RemotePhase.KeyExchange)
        {
            // This side's KEXINIT is its second write. The clock runs again by then.
            await wire.Second.WriteAsync("SSH-2.0-Silent\r\n"u8.ToArray(), Token);
            await TransportRun.UntilAsync(() => watched.Writes.Length == 2);
        }

        _clock.Advance(TransportRun.ConnectTimeout);

        RemoteTimeoutException late = await Assert.ThrowsAsync<RemoteTimeoutException>(() => connect);
        Assert.Equal(phase, late.Phase);
        Assert.Contains($"{phase} of the connection to {TransportRun.Endpoint}", late.Message, StringComparison.Ordinal);
        Assert.Equal(TransportRun.Endpoint, late.Endpoint);
        Assert.Equal(1, watched.Disposals);
        Assert.False(watched.IsReading);
        Assert.False(watched.IsWriting);
    }

    // The person has answered by then, so it is the server that is waited for and not the verifier.
    [Fact(Timeout = 30_000)]
    public async Task A_server_that_never_changes_its_keys_is_a_timeout_of_the_key_exchange()
    {
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            Outgoing = static payload => payload.Span[0] == SshMessage.NewKeys ? [] : [payload],
        };
        await using var run = new TransportRun(_clock, server);
        Task<SshTransport> connect = run.ConnectAsync();
        await run.Peer.ReceivedAsync(SshMessage.NewKeys, Token);

        _clock.Advance(TransportRun.ConnectTimeout);

        RemoteTimeoutException late = await Assert.ThrowsAsync<RemoteTimeoutException>(() => connect);
        Assert.Equal(RemotePhase.KeyExchange, late.Phase);
        Assert.Equal(TransportRun.Endpoint, late.Endpoint);
    }

    [Fact(Timeout = 30_000)]
    public async Task A_caller_who_has_cancelled_before_gets_the_cancellation_and_a_closed_stream()
    {
        var watched = new WatchedStream(new MemoryDuplex().First);
        var cancelled = new CancellationToken(canceled: true);
        await using var run = new TransportRun(_clock) { Caller = cancelled };

        OperationCanceledException error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            run.ConnectAsync(watched)
        );

        Assert.Equal(cancelled, error.CancellationToken);
        Assert.Equal(1, watched.Disposals);
        Assert.False(watched.IsReading);
    }

    // The verifier does not look at its token here. Nobody waits for it, and what it answers later changes nothing.
    [Theory(Timeout = 30_000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_caller_who_cancels_does_not_wait_for_the_verifier(bool asksForKeyTypes)
    {
        using var caller = new CancellationTokenSource();
        var question = new Question(asksForKeyTypes);
        await using var run = new TransportRun(_clock) { Verifier = question.Verifier, Caller = caller.Token };
        Task<SshTransport> connect = run.ConnectAsync();
        CancellationToken stop = await question.Asked.WaitAsync(Token);

        // The types are asked for so early that the send loop may not have begun, and a connect that ends before it says nothing.
        await TransportRun.UntilAsync(() => run.Wire.Writes.Length > 0);

        await caller.CancelAsync();

        OperationCanceledException error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connect);
        Assert.Equal(caller.Token, error.CancellationToken);
        await TransportRun.UntilAsync(() => stop.IsCancellationRequested);
        question.Accept();
        Assert.Equal(1, run.Wire.Disposals);
        Assert.False(run.Wire.IsReading);
        Assert.Equal(11u, run.GoodbyeInTheClear());
    }

    // While a person thinks, the server may give up. The connect notices, although it opens no packet meanwhile.
    [Theory(Timeout = 30_000)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task A_server_that_hangs_up_ends_the_wait_for_the_verifier(bool asksForKeyTypes, bool breaks)
    {
        var question = new Question(asksForKeyTypes);
        await using var run = new TransportRun(_clock) { Verifier = question.Verifier };
        Task<SshTransport> connect = run.ConnectAsync();
        CancellationToken stop = await question.Asked.WaitAsync(Token);

        run.Peer.Cut(breaks ? new IOException("The cable is out.") : null);

        RemoteConnectionException lost = await Assert.ThrowsAsync<RemoteConnectionException>(() => connect);
        Assert.Equal(asksForKeyTypes ? RemotePhase.KeyExchange : RemotePhase.HostKeyVerification, lost.Phase);
        Assert.True(lost.IsTransient);
        Assert.Equal(breaks, lost.InnerException is IOException);
        await TransportRun.UntilAsync(() => stop.IsCancellationRequested);
        question.Accept();
    }

    // A server that shares no cipher with this side closes as soon as it has read the KEXINIT, and may do so without a word. The
    // connect has both offers by then, so it says what the two lack and not that the server is gone. Which of the two is noticed
    // first is a matter of microseconds, and a single connect would not show an order that is wrong now and then.
    [Theory(Timeout = 30_000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_server_that_shares_nothing_and_closes_at_once_is_reported_as_that(bool saysWhy)
    {
        await using var run = new TransportRun(_clock);
        for (int turn = 0; turn < 200; turn++)
        {
            var wire = new MemoryDuplex();
            Task server = RefuseAsync(wire.Second, saysWhy);

            SshAlgorithmException refused = await Assert.ThrowsAsync<SshAlgorithmException>(() => run.ConnectAsync(wire.First));

            Assert.Equal(SshAlgorithmKind.Cipher, refused.Kind);
            Assert.Contains("aes192-ctr", refused.Message, StringComparison.Ordinal);
            await server;
        }
    }

    // A console application that reads the answer from the keyboard blocks its thread. It must not be one the connect needs.
    [Fact(Timeout = 30_000)]
    public async Task A_verifier_that_blocks_its_thread_holds_nobody_up()
    {
        var answered = new ManualResetEventSlim();
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var verifier = new TransportVerifier
        {
            Judge = (_, _) =>
            {
                asked.SetResult();
                answered.Wait(TimeSpan.FromSeconds(20), CancellationToken.None);
                return ValueTask.FromResult(HostKeyDecision.Accept);
            },
        };
        await using var run = new TransportRun(_clock) { Verifier = verifier };
        Task<SshTransport> connect = run.ConnectAsync();
        await asked.Task.WaitAsync(Token);

        run.Peer.Cut();

        await Assert.ThrowsAsync<RemoteConnectionException>(() => connect);
        answered.Set();
    }

    // While the verifier is asked a read is pending. A stream that does not end it when it is disposed may still write into the
    // buffer, so that must not go back to the pool, where somebody else would get it.
    [Fact(Timeout = 30_000)]
    public async Task A_read_that_outlives_the_connect_keeps_its_buffer()
    {
        using var caller = new CancellationTokenSource();
        var question = new Question(asksForKeyTypes: false);
        await using var run = new TransportRun(_clock) { Verifier = question.Verifier, Caller = caller.Token };
        run.Wire.IgnoresDispose = true;
        Task<SshTransport> connect = run.ConnectAsync();
        await question.Asked.WaitAsync(Token);
        await TransportRun.UntilAsync(() => run.Wire.IsReading);
        Assert.Equal(1, run.Wire.ReadBuffers);
        byte[] buffer = run.Wire.Buffers[0];

        // A server that read the goodbye would hang up and so end the read.
        run.Peer.PauseReading();
        await caller.CancelAsync();
        await TransportRun.UntilAsync(() =>
        {
            _clock.Advance(TimeSpan.FromSeconds(1));
            return connect.IsCompleted;
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connect);

        // It would be cleared on its way to the pool, by a loop that has had the time for it.
        for (int turn = 0; turn < 200; turn++)
        {
            Assert.True(run.Wire.IsReading);
            Assert.True(buffer.AsSpan().ContainsAnyExcept((byte)0));
            await Task.Yield();
        }

        run.Peer.Cut();
        await TransportRun.UntilAsync(() => !run.Wire.IsReading);
        question.Accept();
    }

    [Theory(Timeout = 30_000)]
    [InlineData(false)]
    [InlineData(true)]
    public Task What_a_verifier_throws_after_the_connect_has_ended_is_observed(bool asksForKeyTypes) =>
        LateFailure.IsObservedAsync(async late =>
        {
            var question = new Question(asksForKeyTypes);
            await using var run = new TransportRun(_clock) { Verifier = question.Verifier };
            Task<SshTransport> connect = run.ConnectAsync();
            await question.Asked.WaitAsync(Token);
            run.Peer.Cut();
            await Assert.ThrowsAsync<RemoteConnectionException>(() => connect);
            question.Fail(late);
        });

    [Theory(Timeout = 30_000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_time_a_person_takes_does_not_count(bool asksForKeyTypes)
    {
        var question = new Question(asksForKeyTypes);
        await using var run = new TransportRun(_clock) { Verifier = question.Verifier };
        Task<SshTransport> connect = run.ConnectAsync();
        await question.Asked.WaitAsync(Token);

        _clock.Advance(10 * TransportRun.ConnectTimeout);
        question.Accept();

        await connect;
        await run.LogInAsync();
        await run.EndAsync();
    }

    // All that the server says in the first exchange is there before the answer is, and then the server waits for this side. So
    // the connect goes on with what it has, while a read is pending that nothing will end.
    [Fact(Timeout = 30_000)]
    public async Task What_came_while_the_verifier_was_asked_is_opened_as_soon_as_it_has_answered()
    {
        var question = new Question(asksForKeyTypes: false);
        var last = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            SignatureAlgorithms = ["rsa-sha2-256"],
            Outgoing = payload =>
            {
                if (payload.Span[0] == SshMessage.ExtInfo)
                {
                    last.SetResult();
                }

                return [payload];
            },
        };
        await using var run = new TransportRun(_clock, server) { Verifier = question.Verifier };
        Task<SshTransport> connect = run.ConnectAsync();
        await question.Asked.WaitAsync(Token);

        // NEWKEYS and EXT_INFO leave right behind the server's reply.
        await last.Task.WaitAsync(Token);
        await TransportRun.UntilAsync(() => run.Wire.IsReading);
        Assert.False(connect.IsCompleted);
        question.Accept();

        SshTransport transport = await connect;
        await run.LogInAsync();
        Assert.Equal(["rsa-sha2-256"], transport.Extensions.SignatureAlgorithms!.AsEnumerable());
        await run.EndAsync();
    }

    // The server sends a megabyte while the verifier is asked. What does not fit into the one buffer stays with the server, and
    // is opened behind the answer as if nothing had been.
    [Fact(Timeout = 30_000)]
    public async Task A_server_that_sends_on_while_the_verifier_is_asked_fills_one_buffer_and_no_more()
    {
        const int Consumed = 8 * 1024;
        var question = new Question(asksForKeyTypes: false);
        await using var run = new TransportRun(_clock) { Verifier = question.Verifier };
        Task<SshTransport> connect = run.ConnectAsync();
        await question.Asked.WaitAsync(Token);

        byte[] nothing = TransportMessage.Data(SshMessage.Ignore, 32 * 1024);
        Task sending = Task.WhenAll(Enumerable.Range(0, 32).Select(_ => run.Peer.SendAsync(nothing)));
        await TransportRun.UntilAsync(() => run.Wire.BytesRead >= SshTransport.BufferSize && !run.Wire.IsReading);

        Assert.InRange(run.Wire.BytesRead, SshTransport.BufferSize, SshTransport.BufferSize + Consumed);
        Assert.False(sending.IsCompleted);
        question.Accept();
        await connect;
        await sending;
        await run.LogInAsync();
        Assert.Equal(1, run.Wire.ReadBuffers);
        await run.EndAsync();
    }

    // Nothing but Accept and AcceptCertificate goes on, whatever number an application makes up.
    [Theory(Timeout = 30_000)]
    [InlineData(HostKeyDecision.Reject)]
    [InlineData((HostKeyDecision)7)]
    public async Task Every_other_answer_than_accept_ends_the_connect(HostKeyDecision decision)
    {
        var verifier = new TransportVerifier { Judge = (_, _) => ValueTask.FromResult(decision) };
        await using var run = new TransportRun(_clock) { Verifier = verifier };

        SshHostKeyException refused = await Assert.ThrowsAsync<SshHostKeyException>(() => run.ConnectAsync());

        Assert.Null(refused.Status);
        Assert.False(refused.IsTransient);
        Assert.Equal(PeerKeys.Ed25519Host.PublicKey, refused.Context.Key);
        Assert.Equal(TransportRun.Endpoint, refused.Endpoint);
        Assert.Contains(PeerKeys.Ed25519Host.PublicKey.Fingerprint, refused.Message, StringComparison.Ordinal);

        // This side has not changed its keys for a host that it does not trust.
        Assert.Equal(9u, run.GoodbyeInTheClear());
    }

    [Theory(Timeout = 30_000)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task What_the_verifier_throws_comes_out_as_it_is(bool asksForKeyTypes, bool isCancellation)
    {
        Exception thrown = isCancellation
            ? new OperationCanceledException("The dialog was closed.")
            : new InvalidOperationException("The store is gone.");
        WatchedStream? wire = null;
        var verifier = new TransportVerifier
        {
            KeyTypes = async _ =>
            {
                // As above: a connect that ends before its send loop has begun says no goodbye.
                await TransportRun.UntilAsync(() => wire!.Writes.Length > 0);
                return asksForKeyTypes ? throw thrown : [];
            },
            Judge = async (_, _) =>
            {
                await Task.Yield();
                throw thrown;
            },
        };
        await using var run = new TransportRun(_clock) { Verifier = verifier };
        wire = run.Wire;

        Exception? error = await Record.ExceptionAsync(() => run.ConnectAsync());

        Assert.Same(thrown, error);
        Assert.Equal(1, run.Wire.Disposals);
        Assert.Equal(11u, run.GoodbyeInTheClear());
    }

    // An exception of a verifier that knows more than Accept and Reject keeps its status, and the server hears why.
    [Fact(Timeout = 30_000)]
    public async Task The_verifiers_own_host_key_exception_is_a_host_key_that_was_refused()
    {
        SshHostKeyException? thrown = null;
        var verifier = new TransportVerifier
        {
            Judge = (context, _) =>
            {
                thrown = new SshHostKeyException("The key was withdrawn.", context, HostKeyStatus.Revoked);
                throw thrown;
            },
        };
        await using var run = new TransportRun(_clock) { Verifier = verifier };

        SshHostKeyException refused = await Assert.ThrowsAsync<SshHostKeyException>(() => run.ConnectAsync());

        Assert.Same(thrown, refused);
        Assert.Equal(9u, run.GoodbyeInTheClear());
    }

    // Plays a server that has another cipher than this side: reads the KEXINIT, and closes, with a DISCONNECT or without.
    private static async Task RefuseAsync(MemoryDuplexStream stream, bool saysWhy)
    {
        using var sealer = new PacketSealer();
        KexLists lists = KexLists.Offer(TransportRun.Policy, [], ChaChaPlace.AsListed) with
        {
            CiphersToServer = ["aes192-ctr"],
            CiphersToClient = ["aes192-ctr"],
        };
        await stream.WriteAsync("SSH-2.0-Old\n"u8.ToArray(), Token);
        await stream.WriteAsync(Seal(KexInit.Create(lists).Payload.Span), Token);

        // The client may find out first, from what is on the wire by now, and be gone without a KEXINIT.
        byte[] received = new byte[8192];
        int length = 0;
        int read;
        do
        {
            read = await stream.ReadAsync(received.AsMemory(length), Token);
            length += read;
        } while (read > 0 && TransportMessage.InTheClear(received[..length]).Count == 0);

        if (saysWhy)
        {
            byte[] goodbye = TransportMessage.Of(
                SshMessage.Disconnect,
                static message =>
                {
                    message.WriteUInt32(3);
                    message.WriteText("No matching cipher was found.");
                    message.WriteText("");
                }
            );

            // It fails when the client has found out first and is gone.
            _ = await Record.ExceptionAsync(async () => await stream.WriteAsync(Seal(goodbye), Token));
        }

        await stream.DisposeAsync();

        byte[] Seal(ReadOnlySpan<byte> payload)
        {
            byte[] packet = new byte[payload.Length + PacketSealer.MaxOverhead];
            payload.CopyTo(packet.AsSpan(PacketSealer.PayloadOffset));
            return packet[..sealer.Seal(packet, payload.Length)];
        }
    }

    // A server with the lists that tools/remote/offers.json records of one of the test servers. The scripted server has no code
    // for what the module does not have, and is never asked for it.
    internal static SshServerPeerOptions RecordedServer(string name, TimeProvider time, TimeSpan kexInitDelay)
    {
        using JsonDocument offers = JsonDocument.Parse(File.ReadAllBytes(RepositoryFiles.Path("tools/remote/offers.json")));
        JsonElement offer = offers.RootElement.GetProperty(name);
        return new SshServerPeerOptions
        {
            Time = time,
            KexInitDelay = kexInitDelay,
            KeyExchanges = Names("kex"),
            Markers = [],
            HostKeyAlgorithms = Names("hostKeys"),
            HostKeys = [PeerKeys.Ed25519Host],
            Ciphers = Names("ciphers"),
            Macs = Names("macs"),
        };

        string[] Names(string list) => [.. offer.GetProperty(list).EnumerateArray().Select(static item => item.GetString()!)];
    }

    // One question to the application that the test answers when it wants to. The other one is answered at once.
    private sealed class Question
    {
        private readonly TaskCompletionSource<CancellationToken> _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _answered = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Question(bool asksForKeyTypes) =>
            Verifier = new TransportVerifier
            {
                KeyTypes = async token =>
                {
                    await WaitAsync(asksForKeyTypes, token);
                    return [];
                },
                Judge = async (_, token) =>
                {
                    await WaitAsync(!asksForKeyTypes, token);
                    return HostKeyDecision.Accept;
                },
            };

        public TransportVerifier Verifier { get; }

        // Ends when the application is asked, with the token it is given.
        public Task<CancellationToken> Asked => _asked.Task;

        public void Accept() => _answered.TrySetResult();

        public void Fail(Exception error) => _answered.TrySetException(error);

        private async Task WaitAsync(bool isTheOne, CancellationToken token)
        {
            if (isTheOne)
            {
                _asked.SetResult(token);
                await _answered.Task;
            }
        }
    }
}
