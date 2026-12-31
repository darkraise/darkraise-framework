using System.IO.Compression;
using System.Net;
using System.Text;
using Darkraise.Web.Networking;

namespace Darkraise.AotTests.Modules;

internal static class WebNetworkChecks
{
    internal static void Register(List<Check> checks) =>
        checks.Add(
            new(
                "Web/Networking",
                "A request follows a redirect, sends the cookie that came with it for the whole site and reads a compressed answer",
                A_request_is_answered
            )
        );

    private static void A_request_is_answered(CheckContext context)
    {
        var server = new Server();
        using var network = new HttpPageNetwork(
            new PageNetworkOptions { UseProxy = false },
            new PageNetworkSeams
            {
                Resolve = static (_, _) => Task.FromResult<IPAddress[]>([IPAddress.Parse("93.184.216.34")]),
                Connect = (_, _) => Task.FromResult<Stream>(new Connection(server.Answer)),
                IsOnline = static () => true,
                OwnAddresses = static () => [],
            }
        );
        var request = new NetworkRequest { Address = "http://shop.co.uk/", Destination = NetworkDestination.Document };
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using NetworkResponse response = network.SendAsync(request, stop.Token).GetAwaiter().GetResult();
        NetworkContent content = response.ReadAsync(1024, cancellationToken: stop.Token).GetAwaiter().GetResult();
        string text = Encoding.UTF8.GetString(content.Bytes.Span);
        context.Require(
            (response.Status, response.MediaType, text) == (200, "text/html", "<p>caf\u00E9"),
            $"{response.Failure} {response.Reason} {response.Status} {response.MediaType} '{text}'"
        );
        context.Require(response.Address == "http://www.shop.co.uk/page", $"it ended at {response.Address}");
        // The list of public suffixes says that co.uk belongs to nobody, and so takes no cookie.
        context.Require(
            server.Asked is [_, var second] && second.Contains("Cookie: a=1\r\n", StringComparison.OrdinalIgnoreCase),
            $"the server was sent [{string.Join("; ", server.Asked)}]"
        );
    }

    private sealed class Server
    {
        internal List<string> Asked { get; } = [];

        internal byte[] Answer(string head)
        {
            Asked.Add(head);
            if (Asked.Count == 1)
                return Message(
                    "302 Found",
                    "Location: http://www.shop.co.uk/page\r\nSet-Cookie: a=1; Domain=shop.co.uk\r\n"
                        + "Set-Cookie: b=2; Domain=co.uk\r\n",
                    []
                );
            using var packed = new MemoryStream();
            using (var gzip = new GZipStream(packed, CompressionLevel.Fastest))
                gzip.Write("<p>caf\u00E9"u8);
            return Message("200 OK", "Content-Type: text/html; charset=utf-8\r\nContent-Encoding: gzip\r\n", packed.ToArray());
        }

        private static byte[] Message(string status, string headers, byte[] body) =>
            [
                .. Encoding.ASCII.GetBytes(
                    $"HTTP/1.1 {status}\r\n{headers}Content-Length: {body.Length}\r\nConnection: close\r\n\r\n"
                ),
                .. body,
            ];
    }

    // One request goes in and its answer comes out, in memory.
    private sealed class Connection(Func<string, byte[]> answer) : Stream
    {
        private readonly StringBuilder _head = new();
        private readonly TaskCompletionSource<MemoryStream> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            _head.Append(Encoding.ASCII.GetString(buffer, offset, count));
            if (_head.ToString() is var head && head.EndsWith("\r\n\r\n", StringComparison.Ordinal))
                _answer.TrySetResult(new MemoryStream(answer(head)));
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Write(buffer.ToArray(), 0, buffer.Length);
            return ValueTask.CompletedTask;
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            _answer.Task.GetAwaiter().GetResult().Read(buffer, offset, count);

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            (await _answer.Task.WaitAsync(cancellationToken).ConfigureAwait(false)).Read(buffer.Span);

        public override void Flush() { }

        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
