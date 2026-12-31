using Darkraise.Remote;
using Darkraise.Remote.Ssh.Authentication;
using static Darkraise.Tests.Remote.Ssh.Authentication.LoginWire;

namespace Darkraise.Tests.Remote.Ssh.Authentication;

// The readers of what a server says in a login. A payload arrives whole, so what a hostile server can do to one is to end it
// early, to go on, and to lie about lengths and counts.
public sealed class SshAuthenticatorMessagesTests
{
    private static readonly RemoteEndpoint Peer = new("peer.test", 22);

    // A message of each kind, how it reads, and whether something may stand behind it.
    private static readonly (string Name, byte[] Payload, Func<byte[], string> Read, bool MayGoOn)[] Kinds =
    [
        (
            "SERVICE_ACCEPT",
            ServiceAccept,
            payload => SshAuthenticatorMessages.ReadServiceAccept(payload, Peer) ?? "nothing",
            false
        ),
        ("USERAUTH_SUCCESS", Success, ReadSuccess, false),
        ("USERAUTH_FAILURE", Partial("publickey", "password"), ReadFailure, false),
        ("USERAUTH_BANNER", Banner("Welcome"), payload => SshAuthenticatorMessages.ReadBanner(payload, Peer), true),
        ("USERAUTH_PK_OK", [60, .. Field("rsa-sha2-256"), .. Field([1, 2, 3])], ReadPublicKeyOk, false),
        (
            "USERAUTH_PASSWD_CHANGEREQ",
            PasswordChange("Expired."),
            payload => SshAuthenticatorMessages.ReadPasswordChange(payload, Peer),
            false
        ),
        ("USERAUTH_INFO_REQUEST", Questions("name", "text", ("one", true), ("two", false)), ReadQuestions, false),
    ];

    [Fact]
    public void Each_message_reads_as_the_protocol_writes_it()
    {
        string[] expected =
        [
            "ssh-userauth",
            "success",
            "publickey,password partial",
            "Welcome",
            "010203",
            "Expired.",
            "name/text/one+two-",
        ];

        Assert.Equal(expected, Kinds.Select(kind => kind.Read(kind.Payload)));
        Assert.Equal("password", ReadFailure(Failure("password")));
        Assert.Equal("", ReadFailure(Failure()));
        Assert.Equal("//", ReadQuestions(Questions("", "")));
    }

    // The one message that is whole without its field is a SERVICE_ACCEPT: old servers leave the name out.
    [Fact]
    public void A_message_that_ends_early_or_goes_on_is_refused()
    {
        List<string> wrong = [];
        foreach ((string name, byte[] payload, Func<byte[], string> read, bool mayGoOn) in Kinds)
        {
            for (int length = 1; length < payload.Length; length++)
            {
                if (IsRefused(read, payload[..length]) == (name == "SERVICE_ACCEPT" && length == 1))
                {
                    wrong.Add($"{name} of {length} bytes");
                }
            }

            if (IsRefused(read, [.. payload, 0]) == mayGoOn)
            {
                wrong.Add($"{name} with one byte more");
            }
        }

        Assert.Empty(wrong);
    }

    // Each length in a message, set to 4 GiB and to one byte more than there is.
    [Fact]
    public void A_length_that_lies_is_refused_and_no_buffer_is_asked_for_it()
    {
        List<long> requests = [];
        List<string> wrong = [];
        RemoteBuffers.RequestedForTests = requests.Add;
        try
        {
            foreach ((string name, byte[] payload, Func<byte[], string> read, _) in Kinds)
            {
                foreach (uint length in (uint[])[uint.MaxValue, 0x7FFF_FFFF, (uint)payload.Length])
                {
                    // The first field of each message starts behind its number.
                    byte[] lying =
                        payload.Length == 1 ? [.. payload, .. Number(length)] : [payload[0], .. Number(length), .. payload[5..]];
                    if (!IsRefused(read, lying))
                    {
                        wrong.Add($"{name} with the length {length}");
                    }
                }
            }
        }
        finally
        {
            RemoteBuffers.RequestedForTests = null;
        }

        Assert.Empty(wrong);
        Assert.Empty(requests);
    }

    [Theory]
    [InlineData(3u, true)]
    [InlineData(4u, false)]
    [InlineData(uint.MaxValue, false)]
    public void The_number_of_prompts_is_held_against_its_limit_before_they_are_read(uint count, bool isWithin)
    {
        var limits = new RemoteLimits { MaxAuthenticationPrompts = 3 };
        byte[] payload = [60, .. Field(""), .. Field(""), .. Field(""), .. Number(count)];

        RemoteProtocolException error = Assert.Throws<RemoteProtocolException>(() =>
        {
            SshAuthenticatorMessages.ReadInteractiveRequest(payload, limits, Peer);
        });

        // Within the limit it is the missing prompts that are wrong.
        Assert.Equal(isWithin ? null : nameof(RemoteLimits.MaxAuthenticationPrompts), error.Limit);
        Assert.Equal(Peer, error.Endpoint);
    }

    // The application may dispose of a password on another thread while the login writes it, and a request with zeros in its
    // place must not go to the server. Here it happens where the buffer grows, between the look at the secret and its copy.
    [Fact]
    public void A_secret_that_is_cleared_while_it_is_written_is_not_sent()
    {
        var secret = new RemoteSecret(new byte[300]);
        using var message = new WireBuffer(16);
        int requests = 0;
        RemoteBuffers.RequestedForTests = _ =>
        {
            requests++;
            secret.Dispose();
        };
        try
        {
            Assert.Throws<ObjectDisposedException>(() => SshAuthenticatorMessages.WriteSecret(message, secret));
        }
        finally
        {
            RemoteBuffers.RequestedForTests = null;
        }

        Assert.Equal(1, requests);
    }

    private static bool IsRefused(Func<byte[], string> read, byte[] payload)
    {
        try
        {
            read(payload);
            return false;
        }
        catch (RemoteProtocolException e)
        {
            Assert.Equal(Peer, e.Endpoint);
            return true;
        }
    }

    private static string ReadSuccess(byte[] payload)
    {
        SshAuthenticatorMessages.ReadSuccess(payload, Peer);
        return "success";
    }

    private static string ReadFailure(byte[] payload)
    {
        (string[] methods, bool isPartialSuccess) = SshAuthenticatorMessages.ReadFailure(payload, RemoteLimits.Default, Peer);
        return string.Join(',', methods) + (isPartialSuccess ? " partial" : "");
    }

    private static string ReadPublicKeyOk(byte[] payload) =>
        Convert.ToHexString(SshAuthenticatorMessages.ReadPublicKeyOk(payload, Peer));

    private static string ReadQuestions(byte[] payload)
    {
        (string name, string instruction, List<SshInteractivePrompt> prompts) = SshAuthenticatorMessages.ReadInteractiveRequest(
            payload,
            RemoteLimits.Default,
            Peer
        );
        return $"{name}/{instruction}/{string.Concat(prompts.Select(prompt => prompt.Text + (prompt.Echo ? "+" : "-")))}";
    }
}
