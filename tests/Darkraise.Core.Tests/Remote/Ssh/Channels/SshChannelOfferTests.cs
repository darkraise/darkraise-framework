using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Threading.Channels;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Channels;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Ssh.Channels;

// Channels that the server opens (RFC 4254 section 5.1), as whoever takes them sees them. Who is asked at all is the server's
// choice, so most of this is about one that asks too often, too early or for something that is not there.
public sealed class SshChannelOfferTests
{
    private const string Type = "forwarded-tcpip";

    private static readonly byte[] NoData = [];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Timeout = ChannelServer.Limit)]
    public async Task An_offer_goes_to_whoever_takes_its_type_and_nothing_is_said_before_he_answers()
    {
        await using var server = new ChannelServer();
        SshChannel probe = await server.OpenAsync();
        var ports = new OfferQueue();
        var sockets = new OfferQueue();
        server.Client.HandleOffers(Type, ports.Take);
        server.Client.HandleOffers("forwarded-streamlocal@openssh.com", sockets.Take);

        server.Send(SshMessage.ChannelOpen, "forwarded-streamlocal@openssh.com", 7, 100, 100, "/run/app.sock", "");
        server.Send(SshMessage.ChannelOpen, Type, 8, 100, 100);

        (SshChannelOffer socket, byte[] extra) = await sockets.NextAsync();
        Assert.Equal("forwarded-streamlocal@openssh.com", socket.ChannelType);
        byte[] fields = [0, 0, 0, 13, .. "/run/app.sock"u8, 0, 0, 0, 0];
        Assert.Equal(fields, extra);
        (SshChannelOffer port, byte[] nothing) = await ports.NextAsync();
        Assert.Equal(Type, port.ChannelType);
        Assert.Empty(nothing);
        Assert.Empty(await server.FlushAsync(probe));
        Assert.True(ports.IsEmpty);
        Assert.True(sockets.IsEmpty);
    }

    [Fact(Timeout = ChannelServer.Limit)]
    public async Task An_accepted_channel_carries_data_both_ways_until_both_sides_have_closed_it()
    {
        await using var server = new ChannelServer();
        var offers = new OfferQueue();
        server.Client.HandleOffers(Type, offers.Take);
        server.Send(SshMessage.ChannelOpen, Type, 77, 10, 5);

        await using SshChannel channel = (await offers.NextAsync()).Offer.Accept();

        // The server's window and its packets hold from the first byte on.
        Task write = channel.WriteAsync("hello world!"u8.ToArray(), Token).AsTask();
        await server.ExpectAsync("CONFIRM 77 0 2097152 32768", "DATA 77 hello", "DATA 77  worl");
        Assert.False(write.IsCompleted);
        server.Send(SshMessage.ChannelWindowAdjust, channel.Id, 100);
        await write;
        await server.ExpectAsync("DATA 77 d!");

        byte[] buffer = new byte[100];
        server.Send(SshMessage.ChannelData, channel.Id, "and back"u8.ToArray());
        server.Send(SshMessage.ChannelEof, channel.Id);
        Assert.Equal(8, await channel.ReadAsync(buffer, Token));
        Assert.Equal("and back", Encoding.ASCII.GetString(buffer.AsSpan(0, 8)));
        Assert.Equal(0, await channel.ReadAsync(buffer, Token));

        // The other direction is still open.
        await channel.WriteAsync("more"u8.ToArray(), Token);
        await channel.SendEofAsync(Token);
        await channel.DisposeAsync();
        await server.ExpectAsync("DATA 77 more", "EOF 77", "CLOSE 77");
        Assert.Equal(1, server.Client.Count);
        server.Send(SshMessage.ChannelClose, channel.Id);

        // Its number is free again by the time of the next offer.
        server.Send(SshMessage.ChannelOpen, Type, 78, 10, 5);
        (SshChannelOffer next, _) = await offers.NextAsync();
        Assert.Equal(1, server.Client.Count);
        Assert.Equal(0u, next.Accept().Id);
        await server.ExpectAsync("CONFIRM 78 0 2097152 32768");
    }

    // The channel is in use as soon as it is accepted, and its server hears of nothing on it before it knows its number.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task The_confirmation_leaves_ahead_of_all_that_is_sent_on_the_channel()
    {
        await using var server = new ChannelServer();
        SshChannel probe = await server.OpenAsync();
        var offers = new OfferQueue();
        server.Client.HandleOffers(Type, offers.Take);
        server.Link.HoldsSends = true;
        server.Send(SshMessage.ChannelOpen, Type, 77, 100, 100);
        server.Send(SshMessage.ChannelOpen, Type, 78, 100, 100);
        SshChannel used = (await offers.NextAsync()).Offer.Accept();
        SshChannel closed = (await offers.NextAsync()).Offer.Accept();

        Task write = used.WriteAsync("first"u8.ToArray(), Token).AsTask();
        Task<bool> request = used.RequestAsync("a", NoData, Token);
        used.SendEof();
        Task late = closed.WriteAsync("never"u8.ToArray(), Token).AsTask();
        await closed.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => late);
        server.Link.HoldsSends = false;

        var lines = new List<string>();
        while (lines.Count < 6)
        {
            lines.Add(ChannelServer.Describe(await server.ReceiveAsync()));
        }

        await write;
        Assert.False(request.IsCompleted);
        Assert.Equal(
            new[] { "CONFIRM 77 1 2097152 32768", "REQUEST 77 a True", "DATA 77 first", "EOF 77" },
            lines.Where(static line => line.Contains(" 77", StringComparison.Ordinal))
        );
        Assert.Equal(
            new[] { "CONFIRM 78 2 2097152 32768", "CLOSE 78" },
            lines.Where(static line => line.Contains(" 78", StringComparison.Ordinal))
        );
        Assert.Empty(await server.FlushAsync(probe));
        server.Send(SshMessage.ChannelClose, closed.Id);
        await server.SettleAsync(probe);
        Assert.Equal(2, server.Client.Count);
    }

    // No channel that a server opens has an error output, and what comes as one must not use up the window.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task Extended_data_on_an_accepted_channel_is_dropped_and_its_window_given_back()
    {
        await using var server = new ChannelServer(new RemoteLimits { InitialChannelWindow = 40_000 });
        SshChannel probe = await server.OpenAsync();
        var offers = new OfferQueue();
        server.Client.HandleOffers(Type, offers.Take);
        server.Send(SshMessage.ChannelOpen, Type, 77, 100, 100);
        SshChannel channel = (await offers.NextAsync()).Offer.Accept();
        await server.ExpectAsync("CONFIRM 77 1 40000 32768");

        server.Link.HoldsSends = true;
        server.Send(SshMessage.ChannelExtendedData, channel.Id, 1, new byte[20_000]);
        server.Send(SshMessage.ChannelExtendedData, channel.Id, 9, new byte[20_000]);
        await server.SettleAsync(probe);
        server.Link.HoldsSends = false;

        Assert.Equal(new[] { "ADJUST 77 40000" }, await server.FlushAsync(probe));
        server.Send(SshMessage.ChannelData, channel.Id, "data"u8.ToArray());
        Assert.Equal(4, await channel.ReadAsync(new byte[100], Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => channel.ReadErrorAsync(new byte[1], Token).AsTask());
    }

    [Fact(Timeout = ChannelServer.Limit)]
    public async Task A_refusal_tells_the_server_why_whenever_it_comes()
    {
        await using var server = new ChannelServer();
        SshChannel probe = await server.OpenAsync();
        server.Client.HandleOffers(
            "now",
            static (offer, _) => offer.Refuse(SshChannelOpenFailure.AdministrativelyProhibited, "nobody asked for it")
        );
        var offers = new OfferQueue();
        server.Client.HandleOffers("later", offers.Take);

        server.Send(SshMessage.ChannelOpen, "later", 5, 100, 100);
        server.Send(SshMessage.ChannelOpen, "now", 6, 100, 100);
        await server.ExpectAsync("REFUSE 6 1 'nobody asked for it' ''");
        Assert.Equal(2, server.Client.Count);

        (SshChannelOffer later, _) = await offers.NextAsync();
        await Task.Run(() => later.Refuse(SshChannelOpenFailure.ConnectFailed, "no \u00e4nswer"), Token);
        await server.ExpectAsync("REFUSE 5 2 'no \u00e4nswer' ''");
        Assert.Equal(1, server.Client.Count);

        // The channel is unknown afterwards.
        Assert.Empty(await server.FlushAsync(probe));
        server.Send(SshMessage.ChannelData, 1, "x");
        await server.BreachAsync();
    }

    // The server writes it into its log, and a message may quote what a target or a system has said.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task The_text_of_a_refusal_is_escaped_and_cut()
    {
        await using var server = new ChannelServer();
        var offers = new OfferQueue();
        server.Client.HandleOffers(Type, offers.Take);
        for (int i = 0; i < 3; i++)
        {
            server.Send(SshMessage.ChannelOpen, Type, 77, 100, 100);
        }

        (await offers.NextAsync()).Offer.Refuse(SshChannelOpenFailure.ConnectFailed, "a\r\nb\u001b[2J");
        (await offers.NextAsync()).Offer.Refuse(SshChannelOpenFailure.ConnectFailed, new string('x', 40_000));
        (await offers.NextAsync()).Offer.Refuse(SshChannelOpenFailure.ConnectFailed, "");

        await server.ExpectAsync(
            @"REFUSE 77 2 'a\r\nb\u001B[2J' ''",
            $"REFUSE 77 2 '{new string('x', 256)}\u2026(+39744 chars)' ''",
            "REFUSE 77 2 '' ''"
        );
    }

    [Theory(Timeout = ChannelServer.Limit)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_offer_is_answered_once(bool isAccepted)
    {
        await using var server = new ChannelServer();
        SshChannel probe = await server.OpenAsync();
        var offers = new OfferQueue();
        server.Client.HandleOffers(Type, offers.Take);
        server.Send(SshMessage.ChannelOpen, Type, 77, 100, 100);
        (SshChannelOffer offer, _) = await offers.NextAsync();

        // Without a message there is no answer.
        Assert.Throws<ArgumentNullException>(() => offer.Refuse(SshChannelOpenFailure.ConnectFailed, null!));
        if (isAccepted)
        {
            _ = offer.Accept();
        }
        else
        {
            offer.Refuse(SshChannelOpenFailure.ConnectFailed, "no");
        }

        int count = server.Client.Count;
        Assert.Throws<InvalidOperationException>(() => offer.Accept());
        Assert.Throws<InvalidOperationException>(() => offer.Refuse(SshChannelOpenFailure.ConnectFailed, "no"));

        Assert.Equal(count, server.Client.Count);
        string answer = isAccepted ? "CONFIRM 77 1 2097152 32768" : "REFUSE 77 2 'no' ''";
        Assert.Equal(new[] { answer }, await server.FlushAsync(probe));
    }

    // A type is compared byte by byte. The one that is no UTF-8 would be the same as the third if it were read as text.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task A_type_that_nobody_takes_is_refused_however_close_it_comes()
    {
        await using var server = new ChannelServer();
        SshChannel probe = await server.OpenAsync();
        var offers = new OfferQueue();
        server.Client.HandleOffers("x11", offers.Take);
        server.Client.HandleOffers("\u00e4", offers.Take);
        server.Client.HandleOffers("\ufffd", offers.Take);

        byte[][] types = ["x1"u8.ToArray(), "x111"u8.ToArray(), "X11"u8.ToArray(), [], [0xE4], [0xFF], "x11\0"u8.ToArray()];
        foreach (byte[] type in types)
        {
            server.Send(SshMessage.ChannelOpen, type, 5, 100, 100);
        }

        Assert.Equal(Enumerable.Repeat("REFUSE 5 3 '' ''", types.Length), await server.FlushAsync(probe));
        Assert.True(offers.IsEmpty);
        server.Send(SshMessage.ChannelOpen, "\u00e4", 5, 100, 100);
        Assert.Equal("\u00e4", (await offers.NextAsync()).Offer.ChannelType);
        Assert.Equal(2, server.Client.Count);
    }

    [Fact(Timeout = ChannelServer.Limit)]
    public async Task A_type_has_one_handler()
    {
        await using var server = new ChannelServer();
        var offers = new OfferQueue();
        server.Client.HandleOffers(Type, offers.Take);

        Assert.Throws<InvalidOperationException>(() => server.Client.HandleOffers(Type, static (_, _) => { }));
        Assert.Throws<ArgumentNullException>(() => server.Client.HandleOffers(null!, static (_, _) => { }));
        Assert.Throws<ArgumentNullException>(() => server.Client.HandleOffers("x11", null!));

        server.Send(SshMessage.ChannelOpen, Type, 5, 100, 100);
        Assert.Equal(Type, (await offers.NextAsync()).Offer.ChannelType);
    }

    // An offer that nobody has answered yet takes a place like a channel that is open, whichever side wants the next one.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task Offers_count_against_the_limit_from_their_arrival_on()
    {
        await using var server = new ChannelServer(new RemoteLimits { MaxChannels = 2 });
        var offers = new OfferQueue();
        server.Client.HandleOffers(Type, offers.Take);
        server.Send(SshMessage.ChannelOpen, Type, 5, 100, 100);
        server.Send(SshMessage.ChannelOpen, Type, 6, 100, 100);
        server.Send(SshMessage.ChannelOpen, Type, 7, 100, 100);

        await server.ExpectAsync("REFUSE 7 4 '' ''");
        SshChannelException full = await Assert.ThrowsAsync<SshChannelException>(() => server.StartOpening());
        Assert.Equal(SshChannelOpenFailure.ResourceShortage, full.Reason);
        (SshChannelOffer first, _) = await offers.NextAsync();
        (SshChannelOffer second, _) = await offers.NextAsync();
        Assert.True(offers.IsEmpty);

        // Accepting changes nothing about that, and refusing makes room.
        _ = first.Accept();
        await server.ExpectAsync("CONFIRM 5 0 2097152 32768");
        await Assert.ThrowsAsync<SshChannelException>(() => server.StartOpening());
        second.Refuse(SshChannelOpenFailure.ConnectFailed, "");
        await server.ExpectAsync("REFUSE 6 2 '' ''");
        Task<SshChannel> opening = server.StartOpening();
        server.Confirm(await server.ReceiveAsync());
        Assert.Equal(1u, (await opening).Id);
        server.Send(SshMessage.ChannelOpen, Type, 8, 100, 100);
        await server.ExpectAsync("REFUSE 8 4 '' ''");
        Assert.Equal(2, server.Client.Count);
    }

    // The sum of the windows leaves the second channel no more than one packet. Reserved only when it is accepted, the window of
    // the first one would be the small one here, and nothing at all in a worse case.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task A_window_is_reserved_when_the_offer_comes_and_given_back_when_it_is_refused()
    {
        var limits = new RemoteLimits
        {
            MaxChannels = 2,
            MaxChannelPacketLength = 1_000,
            InitialChannelWindow = 4_000,
            MaxTotalWindow = 5_000,
        };
        await using var server = new ChannelServer(limits);
        var offers = new OfferQueue();
        server.Client.HandleOffers(Type, offers.Take);
        server.Send(SshMessage.ChannelOpen, Type, 5, 100, 100);
        server.Send(SshMessage.ChannelOpen, Type, 6, 100, 100);
        (SshChannelOffer first, _) = await offers.NextAsync();
        (SshChannelOffer second, _) = await offers.NextAsync();

        _ = second.Accept();
        await server.ExpectAsync("CONFIRM 6 0 1000 1000");
        first.Refuse(SshChannelOpenFailure.ConnectFailed, "");
        await server.ExpectAsync("REFUSE 5 2 '' ''");
        server.Send(SshMessage.ChannelOpen, Type, 7, 100, 100);
        _ = (await offers.NextAsync()).Offer.Accept();
        await server.ExpectAsync("CONFIRM 7 1 4000 1000");
    }

    // The server cannot know the number of the channel before it has the confirmation, so a message for it is a guess. One that
    // answers an open is wrong for a channel that this side never asked for, also later.
    [Theory(Timeout = ChannelServer.Limit)]
    [InlineData(SshMessage.ChannelData, false)]
    [InlineData(SshMessage.ChannelExtendedData, false)]
    [InlineData(SshMessage.ChannelEof, false)]
    [InlineData(SshMessage.ChannelClose, false)]
    [InlineData(SshMessage.ChannelOpenConfirmation, false)]
    [InlineData(SshMessage.ChannelOpenFailure, false)]
    [InlineData(SshMessage.ChannelOpenConfirmation, true)]
    [InlineData(SshMessage.ChannelOpenFailure, true)]
    public async Task A_message_that_an_accepted_channel_cannot_get_is_a_breach(byte number, bool isConfirmed)
    {
        await using var server = new ChannelServer();
        var offers = new OfferQueue();
        server.Client.HandleOffers(Type, offers.Take);
        server.Link.HoldsSends = !isConfirmed;
        server.Send(SshMessage.ChannelOpen, Type, 77, 100, 100);
        SshChannel channel = (await offers.NextAsync()).Offer.Accept();
        if (isConfirmed)
        {
            await server.ExpectAsync("CONFIRM 77 0 2097152 32768");
        }

        object[] fields = number switch
        {
            SshMessage.ChannelData => [channel.Id, "x"],
            SshMessage.ChannelExtendedData => [channel.Id, 1, "x"],
            SshMessage.ChannelOpenConfirmation => [channel.Id, 77, 100, 100],
            SshMessage.ChannelOpenFailure => [channel.Id, 1, "", ""],
            _ => [channel.Id],
        };
        server.Send(number, fields);

        await server.BreachAsync();
        await Assert.ThrowsAsync<RemoteProtocolException>(() => channel.Completion);
    }

    // With packets of no byte nothing could ever be sent, and what is cut off is no message.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task An_open_that_is_no_open_reaches_nobody()
    {
        byte[] whole = ChannelServer.Message(SshMessage.ChannelOpen, Type, 77, 100, 100);
        var broken = new List<byte[]> { ChannelServer.Message(SshMessage.ChannelOpen, Type, 77, 100, 0) };
        for (int length = 1; length < whole.Length; length++)
        {
            broken.Add(whole[..length]);
        }

        foreach (byte[] message in broken)
        {
            await using var server = new ChannelServer();
            var offers = new OfferQueue();
            server.Client.HandleOffers(Type, offers.Take);

            server.Link.Deliver(message);

            await server.BreachAsync();
            Assert.True(offers.IsEmpty);
            Assert.Equal(0, server.Client.Count);
        }
    }

    // The connection may end while somebody still connects to the target. He gets a channel like any other that has failed, and
    // the one exception stays as it is however many of them there were.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task An_offer_that_outlives_its_connection_makes_a_channel_that_has_failed()
    {
        await using var server = new ChannelServer();
        var offers = new OfferQueue();
        server.Client.HandleOffers(Type, offers.Take);
        for (int i = 0; i < 61; i++)
        {
            server.Send(SshMessage.ChannelOpen, Type, i, 100, 100);
        }

        var lost = new RemoteConnectionException("The line is dead.", isTransient: true, server.Link.Endpoint);
        server.Link.End(lost);
        await Assert.ThrowsAsync<RemoteConnectionException>(() => server.Link.Closed.WaitAsync(Token));

        (SshChannelOffer refused, _) = await offers.NextAsync();
        refused.Refuse(SshChannelOpenFailure.ConnectFailed, "nobody hears it");
        Assert.Throws<InvalidOperationException>(() => refused.Accept());
        int few = await TraceAfterAsync(times: 10);
        int many = await TraceAfterAsync(times: 50);
        Assert.Equal(few, many);
        await Assert.ThrowsAsync<EndOfStreamException>(server.ReceiveAsync);

        async Task<int> TraceAfterAsync(int times)
        {
            for (int i = 0; i < times; i++)
            {
                SshChannel channel = (await offers.NextAsync()).Offer.Accept();
                Func<Task>[] calls =
                [
                    () => channel.WriteAsync("x"u8.ToArray(), Token).AsTask(),
                    () => channel.SendEofAsync(Token).AsTask(),
                    () => channel.RequestAsync("a", NoData, Token),
                    () => channel.ReadAsync(new byte[1], Token).AsTask(),
                    () => channel.Completion,
                ];
                foreach (Func<Task> call in calls)
                {
                    Assert.Same(lost, await Record.ExceptionAsync(call));
                }

                channel.SendEof();
                await channel.DisposeAsync();
            }

            return lost.StackTrace!.Length;
        }
    }

    // What waits on an accepted channel ends with the connection, also when the confirmation has not left.
    [Theory(Timeout = ChannelServer.Limit)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_end_of_the_connection_ends_what_waits_on_an_accepted_channel(bool isConfirmed)
    {
        await using var server = new ChannelServer();
        var offers = new OfferQueue();
        server.Client.HandleOffers(Type, offers.Take);
        server.Link.HoldsSends = !isConfirmed;
        server.Send(SshMessage.ChannelOpen, Type, 77, 0, 100);
        SshChannel channel = (await offers.NextAsync()).Offer.Accept();
        if (isConfirmed)
        {
            await server.ExpectAsync("CONFIRM 77 0 2097152 32768");
        }

        Task[] waiting =
        [
            channel.ReadAsync(new byte[1], Token).AsTask(),
            channel.WriteAsync("x"u8.ToArray(), Token).AsTask(),
            channel.SendEofAsync(Token).AsTask(),
            channel.RequestAsync("a", NoData, Token),
            channel.Completion,
        ];
        var lost = new RemoteConnectionException("The line is dead.", isTransient: true);

        server.Link.End(lost);

        foreach (Task wait in waiting)
        {
            Assert.Same(lost, await Assert.ThrowsAsync<RemoteConnectionException>(() => wait));
        }
    }

    [Fact(Timeout = ChannelServer.Limit)]
    public async Task What_the_handler_throws_ends_the_connection()
    {
        await using var server = new ChannelServer();
        var breach = new RemoteProtocolException("The server sent an address that is none.", server.Link.Endpoint);
        server.Client.HandleOffers(Type, (_, _) => throw breach);

        server.Send(SshMessage.ChannelOpen, Type, 77, 100, 100);

        Assert.Same(breach, await server.BreachAsync());
    }

    // Under one of the locks this would wait for ever.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task The_handler_is_called_under_no_lock_and_may_answer_at_once()
    {
        await using var server = new ChannelServer();
        SshChannel probe = await server.OpenAsync();
        SshChannel? accepted = null;
        server.Client.HandleOffers(
            Type,
            (offer, _) =>
            {
                server.PassThroughLocks();
                accepted = offer.Accept();
                server.PassThroughLocks();
            }
        );

        server.Send(SshMessage.ChannelOpen, Type, 77, 100, 100);

        await server.ExpectAsync("CONFIRM 77 1 2097152 32768");
        await server.SettleAsync(probe);
        Assert.Equal(1u, accepted!.Id);
    }

    // A refused offer gives its place back at once, so the limit of channels does not stop a server that opens and does not read.
    // What is owed to it does, and whoever refuses hears nothing of that.
    [Theory(Timeout = ChannelServer.Limit)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_server_that_opens_and_does_not_read_is_owed_a_limited_number_of_refusals(bool isLater)
    {
        await using var server = new ChannelServer(new RemoteLimits { MaxPendingReplies = 6 });
        SshChannel probe = await server.OpenAsync();
        var offers = new OfferQueue();
        server.Client.HandleOffers("later", offers.Take);
        server.Client.HandleOffers("now", static (offer, _) => offer.Refuse(SshChannelOpenFailure.ConnectFailed, "no"));
        server.Link.HoldsSends = true;
        for (int i = 0; i < 6; i++)
        {
            await RefuseOneAsync();
        }

        await server.SettleAsync(probe);
        Assert.False(server.Link.Closed.IsCompleted);
        await RefuseOneAsync();

        RemoteProtocolException breach = await server.BreachAsync();
        Assert.Equal(nameof(RemoteLimits.MaxPendingReplies), breach.Limit);

        async Task RefuseOneAsync()
        {
            server.Send(SshMessage.ChannelOpen, isLater ? "later" : "now", 5, 100, 100);
            if (isLater)
            {
                (await offers.NextAsync()).Offer.Refuse(SshChannelOpenFailure.ConnectFailed, "no");
            }
        }
    }

    // Each offer carries its number as text, and its channel sends that back: so a channel that got the number, the window or the
    // data of another one shows, and so does an answer that is missing or came twice.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task Offers_that_many_threads_answer_at_once_each_get_their_own_answer()
    {
        const int Offers = 300;
        await using var server = new ChannelServer();
        var answering = new ConcurrentBag<Task>();
        server.Client.HandleOffers(
            Type,
            (offer, extra) =>
            {
                string name = new WireReader(extra, "The offer").ReadText();
                answering.Add(Task.Run(() => AnswerAsync(offer, name), Token));
            }
        );
        for (int i = 0; i < Offers; i++)
        {
            server.Send(SshMessage.ChannelOpen, Type, i, 1_000, 1_000, i.ToString(CultureInfo.InvariantCulture));
        }

        var said = new Dictionary<string, List<string>>();
        var numbers = new Dictionary<string, uint>();
        var inUse = new HashSet<uint>();
        for (int over = 0; over < Offers; )
        {
            string line = ChannelServer.Describe(await server.ReceiveAsync());
            string[] words = line.Split(' ');
            string name = words[1];
            if (!said.TryGetValue(name, out List<string>? lines))
            {
                said[name] = lines = [];
            }

            lines.Add(words[0] == "DATA" ? line : words[0]);
            switch (words[0])
            {
                case "CONFIRM":
                    numbers[name] = uint.Parse(words[2], CultureInfo.InvariantCulture);
                    Assert.True(inUse.Add(numbers[name]), $"Two channels have the number {words[2]}.");
                    break;
                case "CLOSE":
                    // Its number may name another channel as soon as this has arrived.
                    inUse.Remove(numbers[name]);
                    server.Send(SshMessage.ChannelClose, numbers[name]);
                    over++;
                    break;
                case "REFUSE":
                    over++;
                    break;
            }
        }

        await Task.WhenAll(answering);
        Assert.Equal(Offers, said.Count);
        foreach ((string name, List<string> lines) in said)
        {
            string[] expected = IsRefused(name) ? ["REFUSE"] : ["CONFIRM", $"DATA {name} {name}", "EOF", "CLOSE"];
            Assert.Equal(expected, lines);
        }

        while (server.Client.Count > 0)
        {
            await Task.Delay(1, Token);
        }

        static bool IsRefused(string name) => name[^1] is '3' or '7';

        static async Task AnswerAsync(SshChannelOffer offer, string name)
        {
            await Task.Yield();
            if (IsRefused(name))
            {
                offer.Refuse(SshChannelOpenFailure.ConnectFailed, "");
                return;
            }

            SshChannel channel = offer.Accept();
            await channel.WriteAsync(Encoding.ASCII.GetBytes(name), Token);
            await channel.SendEofAsync(Token);
            await channel.DisposeAsync();
        }
    }

    // Keeps what is offered until the test takes it, with a copy of what stood behind the maximum packet.
    private sealed class OfferQueue
    {
        private readonly Channel<(SshChannelOffer Offer, byte[] Extra)> _offers = Channel.CreateUnbounded<(
            SshChannelOffer Offer,
            byte[] Extra
        )>();

        public bool IsEmpty => _offers.Reader.Count == 0;

        public void Take(SshChannelOffer offer, ReadOnlySpan<byte> extra) =>
            Assert.True(_offers.Writer.TryWrite((offer, extra.ToArray())));

        public async Task<(SshChannelOffer Offer, byte[] Extra)> NextAsync() => await _offers.Reader.ReadAsync(Token);
    }
}
