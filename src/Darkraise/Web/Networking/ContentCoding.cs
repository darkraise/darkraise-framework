using System.IO.Compression;

namespace Darkraise.Web.Networking;

/// <summary>Undoes the <c>Content-Encoding</c> of a body, also one of several layers.</summary>
internal static class ContentCoding
{
    /// <summary>What the servers are told as <c>Accept-Encoding</c>.</summary>
    public const string Accepted = "gzip, deflate, br";

    // Servers pack a body twice by mistake, and nobody more often. Each layer can make the next one a thousand times larger, and
    // what comes out of the last may still be nothing, so that no limit on the size ends the work.
    private const int MaxLayers = 2;

    /// <summary>Gets the layers of a body, the outermost one last.</summary>
    /// <param name="values">The values of <c>Content-Encoding</c>.</param>
    /// <returns>The names in lower case; empty for a body that is given on as it is.</returns>
    /// <exception cref="InvalidDataException">One of the layers can be undone and another cannot, or there are too many.</exception>
    public static IReadOnlyList<string> LayersOf(IEnumerable<string> values)
    {
        string[] layers =
        [
            .. values
                .SelectMany(static value => value.Split(','))
                .Select(static name => name.Trim(' ', '\t').ToLowerInvariant())
                .Where(static name => name is not ("" or "identity")),
        ];
        int known = layers.Count(static name => name is "gzip" or "x-gzip" or "deflate" or "br");
        // Some servers write there what is no encoding, such as a charset, and send the body as it is.
        if (known == 0)
            return [];
        return known == layers.Length && known <= MaxLayers
            ? layers
            : throw new InvalidDataException("The body has an encoding that is not known.");
    }

    // Text and tables become five to twenty times smaller.
    private const int MostGrowth = 50;

    /// <summary>Gets the body without its layers.</summary>
    /// <param name="body">The body as it was sent.</param>
    /// <param name="layers">Its layers, the outermost one last.</param>
    /// <param name="free">
    /// How many bytes a layer may unpack to in any case. Past them it may be at most 50 times as large as what has arrived, or a
    /// read fails with <see cref="NetworkFailure.TooLarge"/>.
    /// </param>
    /// <param name="server">The server's name, for that sentence.</param>
    public static Stream Undo(Stream body, IReadOnlyList<string> layers, long free, string server)
    {
        if (layers.Count == 0)
            return body;
        var arrived = new Counted(body);
        body = arrived;
        for (int i = layers.Count - 1; i >= 0; i--)
            body = new Bounded(
                layers[i] switch
                {
                    "br" => new BrotliStream(body, CompressionMode.Decompress),
                    "deflate" => new Inflated(body),
                    _ => new GZipStream(body, CompressionMode.Decompress),
                },
                arrived,
                free,
                server
            );
        return body;
    }

    private abstract class Reader : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public abstract override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default);

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override int Read(byte[] buffer, int offset, int count) =>
            ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class Counted(Stream body) : Reader
    {
        public long Count { get; private set; }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            int read = await body.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            Count += read;
            return read;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                body.Dispose();
            base.Dispose(disposing);
        }
    }

    private sealed class Bounded(Stream layer, Counted arrived, long free, string server) : Reader
    {
        private long _count;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            int read = await layer.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            _count += read;
            return _count <= free || _count / MostGrowth <= arrived.Count
                ? read
                : throw new PageNetworkException(
                    NetworkFailure.TooLarge,
                    $"The answer of {PageFault.Named(server)} is far larger than what was sent."
                );
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                layer.Dispose();
            base.Dispose(disposing);
        }
    }

    // "deflate" is the zlib format, and some servers send the bare data of it: the first byte tells.
    private sealed class Inflated(Stream body) : Reader
    {
        private Stream? _inflated;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_inflated is null)
            {
                byte[] head = new byte[2];
                if (await body.ReadAsync(head.AsMemory(0, 1), cancellationToken).ConfigureAwait(false) == 0)
                    return 0;
                if ((head[0] & 0x0f) == 8)
                {
                    int count = 1 + await body.ReadAsync(head.AsMemory(1), cancellationToken).ConfigureAwait(false);
                    // .NET has an error of the transport's kind for it.
                    if ((head[1] & 0x20) != 0)
                        throw new InvalidDataException("The body asks for a dictionary.");
                    _inflated = new ZLibStream(new Returned(body, head.AsMemory(0, count)), CompressionMode.Decompress);
                }
                else
                    _inflated = new DeflateStream(new Returned(body, head.AsMemory(0, 1)), CompressionMode.Decompress);
            }
            return await _inflated.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _inflated?.Dispose();
                body.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    // A body with the bytes that were read from it in front again.
    private sealed class Returned(Stream body, ReadOnlyMemory<byte> head) : Reader
    {
        private ReadOnlyMemory<byte> _head = head;

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_head.IsEmpty || buffer.IsEmpty)
                return body.ReadAsync(buffer, cancellationToken);
            int count = Math.Min(_head.Length, buffer.Length);
            _head[..count].CopyTo(buffer);
            _head = _head[count..];
            return ValueTask.FromResult(count);
        }
    }
}
