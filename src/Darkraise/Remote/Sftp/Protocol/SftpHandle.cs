using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Sftp.Protocol;

// A file or a directory that is open on the server, which knows it by a few bytes of its own choice. The path is for messages
// alone: by now it may lead to something else. CloseAsync and Leave close it once, however often they are called.
[Experimental("DRREMOTE001")]
internal sealed class SftpHandle(SftpSession session, string path, byte[] value)
{
    private int _isClosed;

    public SftpSession Session { get; } = session;

    public string Path { get; } = path;

    public ReadOnlyMemory<byte> Value { get; } = value;

    public Task<SftpAttributes> GetAttributesAsync(CancellationToken cancellationToken) =>
        Session.AskAsync(
            new SftpMessage(SftpMessageType.FStat).Bytes(Value.Span),
            SftpMessageType.Attributes,
            body => SftpAnswers.Attributes(body, Session.Settings.Endpoint),
            "read the attributes of",
            Path,
            cancellationToken
        );

    // Changes what is not null, with one request for each thing: OpenSSH goes on after a part that failed and reports the last
    // part alone. All of them are under way when this returns. The permissions follow the owner, because a system may take the
    // set-user-ID bit away together with the old one, and the times come last, because a new length changes them.
    public Task SetAttributesAsync(SftpAttributes attributes, CancellationToken cancellationToken)
    {
        // Attributes that cannot be sent throw here, before a part of them is.
        new SftpMessage(SftpMessageType.FSetStat)
            .Attributes(attributes)
            .Release();

        List<Task> changes = [];
        if (attributes.Length is not null)
        {
            changes.Add(SetAsync(new SftpAttributes { Length = attributes.Length }, "set the length of", cancellationToken));
        }

        if (attributes.UserId is not null)
        {
            var owner = new SftpAttributes { UserId = attributes.UserId, GroupId = attributes.GroupId };
            changes.Add(SetAsync(owner, "change the owner of", cancellationToken));
        }

        if (attributes.Permissions is not null)
        {
            var permissions = new SftpAttributes { Permissions = attributes.Permissions };
            changes.Add(SetAsync(permissions, "set the permissions of", cancellationToken));
        }

        if (attributes.LastWriteTime is not null)
        {
            var times = new SftpAttributes
            {
                LastAccessTime = attributes.LastAccessTime,
                LastWriteTime = attributes.LastWriteTime,
            };
            changes.Add(SetAsync(times, "set the times of", cancellationToken));
        }

        return Task.WhenAll(changes);
    }

    // Waits for the server's answer, for it may say only here that a write has failed. The CLOSE is sent behind what was asked
    // before, also when the wait for it is cancelled.
    public Task CloseAsync(CancellationToken cancellationToken) =>
        TryClose() ? Session.CloseHandleAsync(Value, Path, cancellationToken) : Task.CompletedTask;

    // Closes it and waits for nothing. The log hears of a failure.
    public void Leave()
    {
        if (TryClose())
        {
            Session.Post(new SftpMessage(SftpMessageType.Close).Bytes(Value.Span));
        }
    }

    private Task<bool> SetAsync(SftpAttributes change, string operation, CancellationToken cancellationToken) =>
        Session.AskAsync(
            new SftpMessage(SftpMessageType.FSetStat).Bytes(Value.Span).Attributes(change),
            SftpMessageType.Status,
            static _ => true,
            operation,
            Path,
            cancellationToken
        );

    private bool TryClose() => Interlocked.Exchange(ref _isClosed, 1) == 0;
}
