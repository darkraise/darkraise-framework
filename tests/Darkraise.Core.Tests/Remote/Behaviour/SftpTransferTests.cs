using Darkraise.Logging;
using Darkraise.Remote;
using Darkraise.Remote.Connections;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Behaviour;

[Trait("Category", "RemoteServer")]
[Collection("RemoteServers")]
public class SftpTransferTests : SftpBehaviourTests
{
    private const int MiB = 1024 * 1024;
    private const int CutLength = 32 * MiB;

    private static readonly SftpTransferOptions Resume = new() { Resume = true };

    // Every authenticated cipher that a server and the default algorithms have in common. ChaCha20-Poly1305 is only taken with
    // the strict key exchange, which OpenSSH 8.9 does not have, and Dropbear is built without AES-GCM.
    public static TheoryData<string, SshCipherAlgorithm> Ciphers
    {
        get
        {
            var rows = new TheoryData<string, SshCipherAlgorithm>();
            foreach (string server in AnnouncedServers.Ids)
            {
                SshCipherAlgorithm[] ciphers = server switch
                {
                    "openssh-10.6" =>
                    [
                        SshCipherAlgorithm.Aes256Gcm,
                        SshCipherAlgorithm.Aes128Gcm,
                        SshCipherAlgorithm.ChaCha20Poly1305,
                    ],
                    "openssh-8.9" => [SshCipherAlgorithm.Aes256Gcm, SshCipherAlgorithm.Aes128Gcm],
                    _ => [SshCipherAlgorithm.ChaCha20Poly1305],
                };
                foreach (SshCipherAlgorithm cipher in ciphers)
                {
                    rows.Add(server, cipher);
                }
            }

            return rows;
        }
    }

    [Theory(Timeout = 60000)]
    [MemberData(nameof(Ciphers))]
    public async Task Moves_64_MiB_each_way(string server, SshCipherAlgorithm cipher)
    {
        const int length = 64 * MiB;
        await using SftpClient client = await OpenAsync(
            server,
            options => options.Algorithms = new SshAlgorithms { Ciphers = [cipher] }
        );
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        string source = WriteLocalFile("source", length);
        string copy = Path.Combine(LocalFolder, "copy");

        SftpTransferResult up = await client.UploadFileAsync(source, RemotePath("file"), cancellationToken: cancellation);
        SftpTransferResult down = await client.DownloadFileAsync(RemotePath("file"), copy, cancellationToken: cancellation);

        Assert.Equal(cipher, Connection.Info.CipherToServer);
        Assert.Equal(cipher, Connection.Info.CipherToClient);
        Assert.Equal(length, up.Length);
        Assert.Equal(length, down.Length);
        string hash = await HashAsync(source);
        Assert.Equal(hash, await AskHostAsync("sha256sum < file"));
        Assert.Equal(hash, await HashAsync(copy));
    }

    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.Ids), MemberType = typeof(AnnouncedServers))]
    public async Task Goes_on_with_a_download_that_was_cut(string server)
    {
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        string remote = RemotePath("source");
        string local = Path.Combine(LocalFolder, "copy");
        var route = new StoppingRoute(isUpload: false);
        await using (SftpClient first = await OpenAsync(server, route.Use))
        {
            await AskHostAsync($"head -c {CutLength} /dev/urandom > source");
            await CutAsync(first.DownloadFileAsync(remote, local, Resume, cancellationToken: cancellation), route);
        }

        await using SftpClient second = await OpenAsync(server);
        SftpTransferResult result = await second.DownloadFileAsync(remote, local, Resume, cancellationToken: cancellation);

        Assert.InRange(result.ResumedFrom, CutLength / 8, CutLength - 1);
        Assert.Equal(CutLength, result.Length);
        Assert.Equal(await AskHostAsync("sha256sum < source"), await HashAsync(local));
        Assert.Equal([local], Directory.GetFiles(LocalFolder));
    }

    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.Ids), MemberType = typeof(AnnouncedServers))]
    public async Task Goes_on_with_an_upload_that_was_cut(string server)
    {
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        string local = Path.Combine(LocalFolder, "source");
        string remote = RemotePath("copy");
        var route = new StoppingRoute(isUpload: true);
        await using (SftpClient first = await OpenAsync(server, route.Use))
        {
            WriteLocalFile("source", CutLength);
            await CutAsync(first.UploadFileAsync(local, remote, Resume, cancellationToken: cancellation), route);
        }

        await using SftpClient second = await OpenAsync(server);
        SftpTransferResult result = await second.UploadFileAsync(local, remote, Resume, cancellationToken: cancellation);

        Assert.InRange(result.ResumedFrom, CutLength / 8, CutLength - 1);
        Assert.Equal(CutLength, result.Length);
        Assert.Equal(await HashAsync(local), await AskHostAsync("sha256sum < copy"));
        Assert.Equal("copy", await AskHostAsync("ls -A"));
    }

    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.Ids), MemberType = typeof(AnnouncedServers))]
    public async Task Two_clients_share_a_connection(string server)
    {
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        await using SftpClient mover = await OpenAsync(server);
        string source = WriteLocalFile("source", 32 * MiB);
        SftpClient browser = await SftpClient.OpenAsync(Connection, cancellation);
        await using (browser)
        {
            Task<SftpTransferResult> transfer = mover.UploadFileAsync(
                source,
                RemotePath("copy"),
                cancellationToken: cancellation
            );
            for (int i = 0; i < 50; i++)
            {
                Assert.Equal("/home/darkraise", await browser.GetRealPathAsync(".", cancellation));
            }

            await transfer;
        }

        await browser.Completion.WaitAsync(cancellation);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => browser.GetRealPathAsync(".", cancellation));
        Assert.Equal("/home/darkraise", await mover.GetRealPathAsync(".", cancellation));
        Assert.Equal(await HashAsync(source), await AskHostAsync("sha256sum < copy"));
    }

    // The file is longer than what one copy-data is asked to copy. OpenSSH 8.9 has no copy-data, so there the bytes come to this
    // side and go back.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.Ids), MemberType = typeof(AnnouncedServers))]
    public async Task Copies_a_file_on_the_host(string server)
    {
        const int length = 40 * MiB;
        var writes = new MatchingLines(LogLevel.Trace, "SFTP message Write,");
        await using SftpClient client = await OpenAsync(server, options => options.Logger = writes);
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        await AskHostAsync($"head -c {length} /dev/urandom > source; chmod 640 source");
        string source = RemotePath("source");
        string copy = RemotePath("copy");

        SftpTransferResult result = await client.CopyFileAsync(source, copy, cancellationToken: cancellation);

        Assert.Equal(length, result.Length);
        Assert.Equal(server == "openssh-8.9", writes.Count > 0);
        Assert.Equal(await AskHostAsync("sha256sum < source"), await AskHostAsync("sha256sum < copy"));
        Assert.Equal("640 640", await AskHostAsync("echo $(stat -c %a source copy)"));
        SftpException refused = await Assert.ThrowsAsync<SftpException>(() =>
            client.CopyFileAsync(source, copy, cancellationToken: cancellation)
        );
        Assert.Equal(SftpError.FileAlreadyExists, refused.Reason);
        Assert.Equal("copy source", await AskHostAsync("echo $(ls -A)"));
    }

    // Disposes the connection in the middle of a transfer.
    private async Task CutAsync(Task<SftpTransferResult> transfer, StoppingRoute route)
    {
        await Task.WhenAny(transfer, route.Stopped);
        await Connection.DisposeAsync();

        RemoteConnectionException cut = await Assert.ThrowsAsync<RemoteConnectionException>(() => transfer);
        Assert.False(cut.IsTransient);
    }

    // The direct way to the server, on which nothing arrives any more once half the file is through. So a transfer stands still
    // there, however fast the machine is, and the cut never comes too late.
    private sealed class StoppingRoute(bool isUpload) : ConnectionRoute
    {
        private readonly TaskCompletionSource _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Stopped => _stopped.Task;

        // With the smaller window not much of that half can be on its way to the disk or without an answer.
        public void Use(SshConnectionOptions options)
        {
            options.Route = this;
            options.Limits = new RemoteLimits { MaxTransferWindow = 4 * MiB };
        }

        public override async Task<Stream> OpenAsync(ConnectionRequest request, CancellationToken cancellationToken = default) =>
            new StoppingStream(await Direct.OpenAsync(request, cancellationToken), isUpload, _stopped);
    }

    private sealed class StoppingStream(Stream inner, bool isUpload, TaskCompletionSource stopped) : PeerStream
    {
        private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _left = CutLength / 2;

        public override bool CanRead => true;

        public override bool CanWrite => true;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (stopped.Task.IsCompleted)
            {
                await _closed.Task.WaitAsync(cancellationToken);
                throw new ObjectDisposedException(nameof(StoppingStream));
            }

            int read = await inner.ReadAsync(buffer, cancellationToken);
            Count(isUpload ? 0 : read);
            return read;
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await inner.WriteAsync(buffer, cancellationToken);
            Count(isUpload ? buffer.Length : 0);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
                _closed.TrySetResult();
            }

            base.Dispose(disposing);
        }

        private void Count(int moved)
        {
            if (Interlocked.Add(ref _left, -moved) <= 0)
            {
                stopped.TrySetResult();
            }
        }
    }
}
