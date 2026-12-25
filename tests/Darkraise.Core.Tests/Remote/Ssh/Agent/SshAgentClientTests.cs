using Darkraise.Remote;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Keys;
using static Darkraise.Tests.Remote.Ssh.Agent.RecordedAgent;

namespace Darkraise.Tests.Remote.Ssh.Agent;

// The messages of RFC 9987, against a recorded agent and against answers no agent should send. A read size of one byte takes
// each message apart.
public sealed class SshAgentClientTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(int.MaxValue)]
    [InlineData(1)]
    public async Task The_keys_of_an_agent_come_in_its_order_with_its_comments(int readSize)
    {
        var stream = new AgentStream(Answer) { ReadSize = readSize };
        await using SshAgentClient client = await ConnectAsync(stream);

        IReadOnlyList<SshAgentIdentity> identities = await client.GetIdentitiesAsync(Token);

        Assert.Equal(Message([11]), stream.Written);
        string[] types = ["ssh-ed25519", "ecdsa-sha2-nistp256", "ssh-rsa", "ssh-ed25519"];
        Assert.Equal(types, identities.Select(identity => identity.Key.KeyType));
        string[] comments = ["ed25519 of the test", "ecdsa of the test", "rsa of the test", "ed25519 of the test"];
        Assert.Equal(comments, identities.Select(identity => identity.Comment));
        Assert.All(identities, identity => Assert.True(identity.Key.IsSupported));

        // The certificate is an identity of its own, with the key that it certifies.
        string[] fingerprints = [.. Fingerprints, Fingerprints[Ed25519]];
        Assert.Equal(fingerprints, identities.Select(identity => identity.Key.Fingerprint));
        Assert.All(identities.Take(3), identity => Assert.Null(identity.Certificate));
        SshCertificate? certificate = identities[3].Certificate;
        Assert.NotNull(certificate);
        Assert.Equal("test-id", certificate.KeyId);
        Assert.Equal(KeyBlob(3), certificate.Blob.ToArray());
    }

    [Theory]
    [InlineData(Ed25519, SshSignatureAlgorithm.Ed25519, 0u)]
    [InlineData(Ecdsa, SshSignatureAlgorithm.EcdsaNistP256, 0u)]
    [InlineData(Rsa, SshSignatureAlgorithm.RsaSha256, 2u)]
    [InlineData(Rsa, SshSignatureAlgorithm.RsaSha512, 4u)]
    public async Task A_signature_is_asked_for_with_the_flags_of_its_algorithm(
        int key,
        SshSignatureAlgorithm algorithm,
        uint flags
    )
    {
        var stream = new AgentStream(Answer) { ReadSize = 1 };
        await using SshAgentClient client = await ConnectAsync(stream);
        SshAgentIdentity identity = (await client.GetIdentitiesAsync(Token))[key];

        byte[] signature = await client.SignAsync(identity, algorithm, DataToSign, Token);

        byte[] requests = [.. Message([11]), .. Message(SignRequest(KeyBlob(key), DataToSign, flags))];
        Assert.Equal(requests, stream.Written);
        Assert.Equal(Signature(key, flags), signature);
        Assert.True(identity.Key.Verify(algorithm, DataToSign, signature), "the signature does not hold");
    }

    [Fact]
    public async Task A_blob_that_is_no_key_is_left_out_and_every_comment_stays_with_its_key()
    {
        byte[] shortKey = [.. Field("ssh-ed25519"), .. Field(new byte[31])];
        byte[] badName = [.. Field("ssh ed25519\e[2J"), .. Field(new byte[32])];
        byte[] list =
        [
            12,
            .. Number(6),
            .. Field([]),
            .. Field("empty"),
            .. Field(KeyBlob(Ecdsa)),
            .. Field("first"),
            .. Field(shortKey),
            .. Field("cut"),
            .. Field(badName),
            .. Field("not a name"),
            .. Field(KeyBlob(Ed25519)),
            .. Field("second"),
            .. Field([.. Field("ssh-new@example.invalid"), 1, 2, 3]),
            .. Field("unknown"),
        ];
        await using SshAgentClient client = await ConnectAsync(new AgentStream(_ => list));

        IReadOnlyList<SshAgentIdentity> identities = await client.GetIdentitiesAsync(Token);

        string[] comments = ["first", "second", "unknown"];
        Assert.Equal(comments, identities.Select(identity => identity.Comment));
        Assert.Equal(Fingerprints[Ecdsa], identities[0].Key.Fingerprint);
        Assert.Equal(Fingerprints[Ed25519], identities[1].Key.Fingerprint);
        Assert.False(identities[2].Key.IsSupported);
    }

    [Fact]
    public async Task A_comment_comes_as_the_agent_wrote_it()
    {
        byte[] list =
        [
            12,
            .. Number(3),
            .. Field(KeyBlob(Ed25519)),
            .. Field("Schlüssel \e]0;title\a"),
            .. Field(KeyBlob(Ed25519)),
            .. Field([(byte)'a', 0xFF, (byte)'b']),
            .. Field(KeyBlob(Ed25519)),
            .. Field([]),
        ];
        await using SshAgentClient client = await ConnectAsync(new AgentStream(_ => list));

        IReadOnlyList<SshAgentIdentity> identities = await client.GetIdentitiesAsync(Token);

        string[] comments = ["Schlüssel \e]0;title\a", "a\uFFFDb", ""];
        Assert.Equal(comments, identities.Select(identity => identity.Comment));
    }

    [Fact]
    public async Task An_agent_without_keys_lists_none()
    {
        await using SshAgentClient client = await ConnectAsync(new AgentStream(_ => [12, 0, 0, 0, 0]));

        Assert.Empty(await client.GetIdentitiesAsync(Token));
    }

    [Fact]
    public async Task What_is_no_answer_to_the_request_is_malformed()
    {
        byte[] key = Field(KeyBlob(Ed25519));
        byte[] tooMany = Number((uint)RemoteLimits.Default.MaxAgentIdentities + 1);
        (string Name, bool Signs, byte[] Bytes)[] rows =
        [
            ("a message without a type", false, Number(0)),
            ("a length over the limit", false, Number((uint)RemoteLimits.Default.MaxAgentMessageLength + 1)),
            ("a length of 32 set bits", false, Number(uint.MaxValue)),
            ("a success without keys", false, Message([6])),
            ("a request sent back", false, Message([11])),
            ("a type of the first protocol", false, Message([2, 0, 0, 0, 0])),
            ("the failure of an extension", false, Message([28])),
            ("a signature for a list", false, Message([14, .. Field(Signature(Ed25519, 0))])),
            ("a list without a count", false, Message([12])),
            ("a cut count", false, Message([12, 0, 0, 0])),
            ("a count over the limit", false, Message([12, .. tooMany])),
            ("a count of 32 set bits", false, Message([12, .. Number(uint.MaxValue)])),
            ("fewer keys than counted", false, Message([12, .. Number(2), .. key, .. Field("one")])),
            ("a key without a comment", false, Message([12, .. Number(1), .. key])),
            ("a cut comment", false, Message([12, .. Number(1), .. key, .. Number(4), (byte)'o'])),
            ("a key longer than the message", false, Message([12, .. Number(1), .. Number(9), 1])),
            ("a key of 4 GiB", false, Message([12, .. Number(1), .. Number(uint.MaxValue), 1])),
            ("more behind the last key", false, Message([12, .. Number(1), .. key, .. Field("one"), 0])),
            ("more behind an empty list", false, Message([12, .. Number(0), 0])),
            ("a list for a signature", true, Message([12, .. Number(0)])),
            ("a success without a signature", true, Message([6])),
            ("no signature", true, Message([14])),
            ("a cut signature", true, Message([14, .. Field(Signature(Ed25519, 0))[..^1]])),
            ("more behind the signature", true, Message([14, .. Field(Signature(Ed25519, 0)), 0])),
            ("an empty signature", true, Message([14, .. Field([])])),
            ("a signature with a cut name", true, Message([14, .. Field([.. Number(11), .. "ssh-ed"u8])])),
            ("a signature without a name", true, Message([14, .. Field([.. Field([]), .. Field(new byte[64])])])),
            ("a signature of another key type", true, Message([14, .. Field(Signature(Rsa, 4))])),
        ];
        var wrong = new List<string>();
        foreach ((string name, bool signs, byte[] bytes) in rows)
        {
            foreach (int readSize in (int[])[int.MaxValue, 1])
            {
                // The agent hangs up behind it, so a client that waits for more fails too, but as one without an agent.
                var stream = new AgentStream { ReadSize = readSize };
                stream.Send(bytes);
                stream.End();
                await using SshAgentClient client = await ConnectAsync(stream);
                Exception? error = await Record.ExceptionAsync(() =>
                    signs
                        ? client.SignAsync(Identity(Ed25519), SshSignatureAlgorithm.Ed25519, DataToSign, Token)
                        : client.GetIdentitiesAsync(Token)
                );
                if (error is not SshAgentException { Reason: SshAgentError.Malformed, IsTransient: false })
                {
                    wrong.Add($"{name}, {readSize} bytes a read: {error?.ToString() ?? "no exception"}");
                }
            }
        }

        Assert.Empty(wrong);
    }

    // An agent that knows no flags answers a request for SHA-2 with a signature over SHA-1.
    [Theory]
    [InlineData(SshSignatureAlgorithm.RsaSha512, 0u, "'ssh-rsa'", "'rsa-sha2-512'")]
    [InlineData(SshSignatureAlgorithm.RsaSha256, 0u, "'ssh-rsa'", "'rsa-sha2-256'")]
    [InlineData(SshSignatureAlgorithm.RsaSha512, 2u, "'rsa-sha2-256'", "'rsa-sha2-512'")]
    [InlineData(SshSignatureAlgorithm.RsaSha256, 4u, "'rsa-sha2-512'", "'rsa-sha2-256'")]
    public async Task A_signature_of_another_algorithm_is_malformed_and_names_both(
        SshSignatureAlgorithm asked,
        uint flags,
        string came,
        string wanted
    )
    {
        byte[] answer = [14, .. Field(Signature(Rsa, flags))];
        await using SshAgentClient client = await ConnectAsync(new AgentStream(_ => answer));

        SshAgentException error = await Assert.ThrowsAsync<SshAgentException>(() =>
            client.SignAsync(Identity(Rsa), asked, DataToSign, Token)
        );

        Assert.Equal(SshAgentError.Malformed, error.Reason);
        Assert.Contains(came, error.Message, StringComparison.Ordinal);
        Assert.Contains(wanted, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_name_of_a_signature_is_escaped_in_the_message()
    {
        byte[] answer = [14, .. Field([.. Field("ssh\r\n\e[2J" + new string('x', 1_000)), .. Field(new byte[64])])];
        await using SshAgentClient client = await ConnectAsync(new AgentStream(_ => answer));

        SshAgentException error = await Assert.ThrowsAsync<SshAgentException>(() =>
            client.SignAsync(Identity(Ed25519), SshSignatureAlgorithm.Ed25519, DataToSign, Token)
        );

        Assert.Contains(@"ssh\r\n\u001", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(error.Message, char.IsControl);
        Assert.True(error.Message.Length < 300, $"{error.Message.Length} characters");
    }

    [Fact]
    public async Task An_agent_that_says_no_refused()
    {
        await using SshAgentClient client = await ConnectAsync(new AgentStream(_ => [5]));

        SshAgentException list = await Assert.ThrowsAsync<SshAgentException>(() => client.GetIdentitiesAsync(Token));
        SshAgentException signature = await Assert.ThrowsAsync<SshAgentException>(() =>
            client.SignAsync(Identity(Ed25519), SshSignatureAlgorithm.Ed25519, DataToSign, Token)
        );

        Assert.Equal(SshAgentError.Refused, list.Reason);
        Assert.Equal(SshAgentError.Refused, signature.Reason);
    }

    // The buffer for an answer comes from the pool on the thread that reads it, and here that is this one.
    [Fact]
    public void No_buffer_is_made_for_an_answer_over_the_limit()
    {
        var limits = new RemoteLimits { MaxAgentMessageLength = 100 };
        var requested = new List<long>();
        RemoteBuffers.RequestedForTests = requested.Add;
        try
        {
            // A list of one key, whose comment fills the message to the limit.
            byte[] head = [12, .. Number(1), .. Field(KeyBlob(Ed25519))];
            byte[] longest = [.. head, .. Field(new byte[100 - head.Length - 4])];
            Assert.Equal(100, longest.Length);
            Assert.Null(ListNow(longest));
            Assert.Equal(100, requested.Max());

            SshAgentException error = Assert.IsType<SshAgentException>(ListNow([.. longest, 0]));
            Assert.Equal(SshAgentError.Malformed, error.Reason);
            Assert.Contains("MaxAgentMessageLength is 100", error.Message, StringComparison.Ordinal);
            Assert.Equal(
                nameof(RemoteLimits.MaxAgentMessageLength),
                Assert.IsType<RemoteProtocolException>(error.InnerException).Limit
            );
            Assert.Equal(100, requested.Max());
        }
        finally
        {
            RemoteBuffers.RequestedForTests = null;
        }

        Exception? ListNow(byte[] answer)
        {
            Task<SshAgentClient> connect = SshAgentClient.ConnectAsync(
                new StubConnector(new AgentStream(_ => answer)),
                limits,
                Token
            );
            Assert.True(connect.IsCompleted);
            Task list = connect.GetAwaiter().GetResult().GetIdentitiesAsync(Token);
            Assert.True(list.IsCompleted);
            return list.Exception?.InnerException;
        }
    }

    [Fact]
    public async Task An_agent_may_list_as_many_keys_as_the_limit_and_not_one_more()
    {
        var limits = new RemoteLimits { MaxAgentIdentities = 2 };
        byte[] one = [.. Field(KeyBlob(Ed25519)), .. Field("")];
        await using SshAgentClient two = await ConnectAsync(new AgentStream(_ => [12, .. Number(2), .. one, .. one]), limits);
        await using SshAgentClient three = await ConnectAsync(
            new AgentStream(_ => [12, .. Number(3), .. one, .. one, .. one]),
            limits
        );

        Assert.Equal(2, (await two.GetIdentitiesAsync(Token)).Count);
        SshAgentException error = await Assert.ThrowsAsync<SshAgentException>(() => three.GetIdentitiesAsync(Token));

        Assert.Equal(SshAgentError.Malformed, error.Reason);
        Assert.Contains("MaxAgentIdentities is 2", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_request_over_the_limit_is_not_sent()
    {
        // The type, the lengths of the key and the data, and the flags take 13 bytes.
        byte[] blob = KeyBlob(Ed25519);
        var limits = new RemoteLimits { MaxAgentMessageLength = 13 + blob.Length + 40 };
        byte[] answer = [14, .. Field(Signature(Ed25519, 0))];
        var stream = new AgentStream(_ => answer);
        await using SshAgentClient client = await ConnectAsync(stream, limits);

        SshAgentException error = await Assert.ThrowsAsync<SshAgentException>(() =>
            client.SignAsync(Identity(Ed25519), SshSignatureAlgorithm.Ed25519, new byte[41], Token)
        );
        Assert.Equal(SshAgentError.Malformed, error.Reason);
        Assert.Contains("MaxAgentMessageLength", error.Message, StringComparison.Ordinal);
        Assert.Empty(stream.Written);

        await client.SignAsync(Identity(Ed25519), SshSignatureAlgorithm.Ed25519, new byte[40], Token);
        Assert.Equal(Message(SignRequest(blob, new byte[40], 0)), stream.Written);
    }

    [Theory]
    [InlineData(SshAgentError.Unavailable, true)]
    [InlineData(SshAgentError.Refused, false)]
    [InlineData(SshAgentError.Malformed, false)]
    public void Only_an_agent_that_is_not_there_is_worth_another_try(SshAgentError reason, bool isTransient)
    {
        var cause = new IOException("inside");
        var error = new SshAgentException("what went wrong", reason, cause);

        Assert.Equal(reason, error.Reason);
        Assert.Equal(isTransient, error.IsTransient);
        Assert.Equal("what went wrong", error.Message);
        Assert.Same(cause, error.InnerException);
        Assert.Null(error.Endpoint);
    }

    // Whatever a connector outside this module makes of a missing agent.
    [Theory]
    [InlineData("at once")]
    [InlineData("later")]
    public async Task What_a_connector_throws_is_inside_an_unavailable_agent(string moment)
    {
        Exception[] causes =
        [
            new IOException("no pipe"),
            new TimeoutException(),
            new InvalidOperationException(),
            new UnauthorizedAccessException(),
            new RemoteConnectionException("No agent of this kind runs.", isTransient: false),
        ];
        foreach (Exception cause in causes)
        {
            var connector = new StubConnector(_ => moment == "later" ? Task.FromException<Stream>(cause) : throw cause);

            SshAgentException error = await Assert.ThrowsAsync<SshAgentException>(() =>
                SshAgentClient.ConnectAsync(connector, cancellationToken: Token)
            );

            Assert.Equal(SshAgentError.Unavailable, error.Reason);
            Assert.True(error.IsTransient);
            Assert.Same(cause, error.InnerException);
            string named = cause is RemoteException ? cause.Message : cause.GetType().Name;
            Assert.Contains(named, error.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_connector_that_gives_up_by_itself_passes_its_cancellation_on()
    {
        var gaveUp = new OperationCanceledException("enough");

        OperationCanceledException error = await Assert.ThrowsAsync<OperationCanceledException>(() =>
            SshAgentClient.ConnectAsync(new StubConnector(_ => throw gaveUp), cancellationToken: Token)
        );

        Assert.Same(gaveUp, error);
    }

    [Fact]
    public async Task A_cancelled_connect_is_one_whatever_the_connector_makes_of_it()
    {
        using var cancel = new CancellationTokenSource();
        var connector = new StubConnector(_ =>
        {
            cancel.Cancel();
            throw new IOException("closed under way");
        });

        OperationCanceledException error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            SshAgentClient.ConnectAsync(connector, cancellationToken: cancel.Token)
        );

        Assert.Equal(cancel.Token, error.CancellationToken);
    }

    [Fact(Timeout = 30_000)]
    public async Task A_connect_ends_with_its_token_and_a_stream_that_comes_later_is_closed()
    {
        using var cancel = new CancellationTokenSource();
        var opening = new TaskCompletionSource<Stream>(TaskCreationOptions.RunContinuationsAsynchronously);
        var connector = new StubConnector(token =>
        {
            Assert.Equal(cancel.Token, token);
            return opening.Task;
        });
        Task<SshAgentClient> connect = SshAgentClient.ConnectAsync(connector, cancellationToken: cancel.Token);
        Assert.False(connect.IsCompleted);

        await cancel.CancelAsync();
        OperationCanceledException error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connect);
        Assert.Equal(cancel.Token, error.CancellationToken);

        var late = new AgentStream();
        opening.SetResult(late);
        await late.Closed.WaitAsync(Token);
    }

    [Fact]
    public async Task A_connect_with_a_cancelled_token_asks_no_connector()
    {
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();
        bool asked = false;
        var connector = new StubConnector(_ =>
        {
            asked = true;
            return Task.FromResult<Stream>(new AgentStream());
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            SshAgentClient.ConnectAsync(connector, cancellationToken: cancel.Token)
        );

        Assert.False(asked);
    }

    [Fact]
    public async Task An_identity_has_to_be_named()
    {
        await using SshAgentClient client = await ConnectAsync(new AgentStream(Answer));

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            client.SignAsync(null!, SshSignatureAlgorithm.Ed25519, DataToSign, Token)
        );
        Assert.Throws<ArgumentNullException>(() => new SshAgentIdentity(null!, ""));
        Assert.Throws<ArgumentNullException>(() => new SshAgentIdentity(SshPublicKey.FromBlob(KeyBlob(Ed25519)), null!));
    }

    private static SshAgentIdentity Identity(int key) => new(SshPublicKey.FromBlob(KeyBlob(key)), "");

    private static Task<SshAgentClient> ConnectAsync(Stream stream, RemoteLimits? limits = null) =>
        SshAgentClient.ConnectAsync(new StubConnector(stream), limits, Token);
}
