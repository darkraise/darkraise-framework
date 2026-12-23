using Darkraise.Remote;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Sftp;

// A file that is open on the server: its attributes, and that it is closed once, whatever becomes of the wait for that.
public sealed class SftpSessionHandleTests
{
    // The string in which each request names the handle.
    private const string HandleField = "00000003" + "0A00FF";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task The_attributes_are_those_of_the_open_file()
    {
        var link = SftpSessionLinkForTests.Open();

        Task<SftpAttributes> asked = HandleOf(link).GetAttributesAsync(Token);
        SftpSessionLinkForTests.SentMessage request = Assert.Single(link.Messages);
        Assert.Equal(SftpMessageType.FStat, request.Type);
        Assert.Equal(HandleField, Convert.ToHexString(request.Body));

        var attributes = new SftpAttributes
        {
            Type = SftpFileType.File,
            Length = 5_000_000_000,
            UserId = 1_000,
            GroupId = 100,
            Permissions = UnixFileMode.UserRead | UnixFileMode.GroupRead,
            LastAccessTime = DateTimeOffset.FromUnixTimeSeconds(1_000_000_000),
            LastWriteTime = DateTimeOffset.FromUnixTimeSeconds(1_234_567_890),
        };
        link.Say(SftpPeerMessages.Attributes(request.Id, attributes));
        Assert.Equal(attributes, await asked.WaitAsync(Token));
    }

    // OpenSSH goes on after a part that failed and tells of the last part alone. A new length changes the times, and a new owner
    // may take the set-user-ID bit away, so the order is the one in which each lasts.
    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task Each_attribute_is_set_by_a_request_of_its_own()
    {
        var link = SftpSessionLinkForTests.Open();

        Task changing = HandleOf(link).SetAttributesAsync(AllAttributes(), Token);

        // All are under way before the first answer. The flags of the attributes, then what they stand for.
        string[] bodies = [.. link.Messages.Select(message => Convert.ToHexString(message.Body))];
        Assert.Equal(
            [
                HandleField + "00000001" + "000000012A05F200",
                HandleField + "00000002" + "000003E8" + "00000064",
                HandleField + "00000004" + "000009A4",
                HandleField + "00000008" + "3B9ACA00" + "499602D2",
            ],
            bodies
        );
        Assert.All(link.Messages, static message => Assert.Equal(SftpMessageType.FSetStat, message.Type));

        foreach (uint id in (uint[])[4, 1, 3])
        {
            link.Say(SftpPeerMessages.Status(id, SftpError.None));
        }

        Assert.False(changing.IsCompleted);
        link.Say(SftpPeerMessages.Status(2, SftpError.None));
        await changing.WaitAsync(Token);
    }

    [Theory(Timeout = SftpSessionLinkForTests.Limit)]
    [InlineData(1, "set the length of")]
    [InlineData(2, "change the owner of")]
    [InlineData(3, "set the permissions of")]
    [InlineData(4, "set the times of")]
    public async Task What_was_refused_is_told(int refused, string operation)
    {
        var link = SftpSessionLinkForTests.Open();

        Task changing = HandleOf(link).SetAttributesAsync(AllAttributes(), Token);
        for (int i = 1; i <= 4; i++)
        {
            link.Say(SftpPeerMessages.Status((uint)i, i == refused ? SftpError.PermissionDenied : SftpError.None));
        }

        SftpException refusal = await Assert.ThrowsAsync<SftpException>(() => changing.WaitAsync(Token));
        Assert.Equal($"The server refused to {operation} \"/srv/data\": permission denied.", refusal.Message);
        Assert.Equal(SftpError.PermissionDenied, refusal.Reason);
        Assert.Equal("/srv/data", refusal.Path);
    }

    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task Nothing_to_change_is_nothing_to_send()
    {
        var link = SftpSessionLinkForTests.Open();

        await HandleOf(link).SetAttributesAsync(new SftpAttributes(), Token);

        Assert.Empty(link.Messages);
    }

    // The length could be set and the owner not, so nothing is.
    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task Half_a_pair_is_the_callers_mistake_and_nothing_is_sent()
    {
        var link = SftpSessionLinkForTests.Open();
        SftpHandle handle = HandleOf(link);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            handle.SetAttributesAsync(new SftpAttributes { Length = 5, UserId = 1_000 }, Token)
        );
        await Assert.ThrowsAsync<ArgumentException>(() =>
            handle.SetAttributesAsync(new SftpAttributes { Length = 5, LastWriteTime = DateTimeOffset.UnixEpoch }, Token)
        );

        Assert.Empty(link.Messages);
    }

    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task A_handle_is_closed_once()
    {
        var link = SftpSessionLinkForTests.Open();
        SftpHandle handle = HandleOf(link);

        Task closing = handle.CloseAsync(Token);
        await handle.CloseAsync(Token);
        handle.Leave();
        Assert.False(closing.IsCompleted);
        link.Say(SftpPeerMessages.Status(1, SftpError.None));
        await closing.WaitAsync(Token);

        SftpSessionLinkForTests.SentMessage close = Assert.Single(link.Messages);
        Assert.Equal(SftpMessageType.Close, close.Type);
        Assert.Equal(HandleField, Convert.ToHexString(close.Body));
    }

    // Where a server writes to a disk behind a network, this is the only place that tells of a disk that is full.
    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task A_close_that_fails_is_a_failure()
    {
        var link = SftpSessionLinkForTests.Open();

        Task closing = HandleOf(link).CloseAsync(Token);
        link.Say(SftpPeerMessages.Status(1, SftpError.Failure));

        SftpException refusal = await Assert.ThrowsAsync<SftpException>(() => closing.WaitAsync(Token));
        Assert.Equal("The server refused to close \"/srv/data\": failure.", refusal.Message);
    }

    // The wait is over before the CLOSE could leave: from the start, or while it stood in the line for a place.
    [Theory(Timeout = SftpSessionLinkForTests.Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_close_leaves_although_nobody_waits_for_it(bool isCancelledBefore)
    {
        using var cancelling = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var link = SftpSessionLinkForTests.Open(new RemoteLimits { MaxSftpRequests = 1 });
        SftpCall read = link.Read();
        if (isCancelledBefore)
        {
            await cancelling.CancelAsync();
        }

        Task closing = HandleOf(link).CloseAsync(cancelling.Token);
        await cancelling.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => closing.WaitAsync(Token));
        Assert.Single(link.Messages);

        link.Say(SftpPeerMessages.Status(read.Id, SftpError.EndOfFile));
        Assert.Equal([SftpMessageType.Read, SftpMessageType.Close], link.MessageTypes);
        link.Say(SftpPeerMessages.Status(2, SftpError.None));
        Assert.True(link.Session.TryTakePlace());
        Assert.False(link.Session.Completion.IsCompleted);
    }

    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task To_leave_a_handle_closes_it_at_once_and_waits_for_nothing()
    {
        var link = SftpSessionLinkForTests.Open(new RemoteLimits { MaxSftpRequests = 1 });
        SftpHandle handle = HandleOf(link);
        link.Read();

        handle.Leave();
        handle.Leave();
        await handle.CloseAsync(Token);

        Assert.Equal([SftpMessageType.Read, SftpMessageType.Close], link.MessageTypes);
        Assert.Equal(HandleField, Convert.ToHexString(link.Messages[1].Body));
    }

    // The bytes of a handle are the server's own affair: a zero, or what is no text, is as good as any.
    private static SftpHandle HandleOf(SftpSessionLinkForTests link) => new(link.Session, "/srv/data", [0x0A, 0x00, 0xFF]);

    // 04644 in octal: a program that runs as its owner.
    private static SftpAttributes AllAttributes() =>
        new()
        {
            Length = 5_000_000_000,
            UserId = 1_000,
            GroupId = 100,
            Permissions =
                UnixFileMode.SetUser
                | UnixFileMode.UserRead
                | UnixFileMode.UserWrite
                | UnixFileMode.GroupRead
                | UnixFileMode.OtherRead,
            LastAccessTime = DateTimeOffset.FromUnixTimeSeconds(1_000_000_000),
            LastWriteTime = DateTimeOffset.FromUnixTimeSeconds(1_234_567_890),
        };
}
