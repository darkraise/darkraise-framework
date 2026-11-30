using Darkraise.Imaging;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Tests.IO;

public sealed class ByteSourceTests : IDisposable
{
    private const int PayloadLength = 10_000;

    private readonly byte[] _payload = Payload();
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"darkraise-bytesource-{Guid.NewGuid():N}.bin");

    public ByteSourceTests() => File.WriteAllBytes(_path, _payload);

    public void Dispose() => File.Delete(_path);

    [Theory]
    [InlineData("memory")]
    [InlineData("file")]
    [InlineData("seekable")]
    [InlineData("non-seekable")]
    public void EveryAdapter_ReadsTheSameBytes(string kind)
    {
        using IByteSource source = Open(kind);

        Assert.Equal(PayloadLength, source.Length);
        byte[] all = new byte[PayloadLength];
        Assert.Equal(PayloadLength, source.ReadAt(0, all));
        Assert.Equal(_payload, all);

        byte[] tail = new byte[64];
        Assert.Equal(10, source.ReadAt(9990, tail));
        Assert.Equal(_payload[9990..], tail[..10]);

        Assert.Equal(0, source.ReadAt(PayloadLength, tail));
        Assert.Throws<ArgumentOutOfRangeException>(() => source.ReadAt(-1, tail));
    }

    [Fact]
    public void SeekableStream_OffsetZeroIsTheWrapPosition()
    {
        using var stream = new MemoryStream(_payload) { Position = 100 };
        using IByteSource source = ByteSource.FromStream(stream, long.MaxValue);

        Assert.Equal(PayloadLength - 100, source.Length);
        byte[] first = new byte[1];
        Assert.Equal(1, source.ReadAt(0, first));
        Assert.Equal(_payload[100], first[0]);
    }

    [Fact]
    public void NonSeekableStream_PastItsCap_ThrowsImageLimitExceeded()
    {
        Assert.Throws<ImageLimitExceededException>(() =>
            ByteSource.FromStream(new NonSeekableStream(new MemoryStream(_payload)), maxBufferedBytes: PayloadLength - 1)
        );

        using IByteSource source = ByteSource.FromStream(new NonSeekableStream(new MemoryStream(_payload)), PayloadLength);
        Assert.Equal(PayloadLength, source.Length);
    }

    [Theory]
    [InlineData("file")]
    [InlineData("seekable")]
    public async Task ConcurrentReads_AreConsistent(string kind)
    {
        using IByteSource source = Open(kind);
        int mismatches = 0;

        await Task.WhenAll(
            Enumerable
                .Range(0, 8)
                .Select(seed =>
                    Task.Run(() =>
                    {
                        var random = new Random(seed);
                        byte[] buffer = new byte[256];
                        for (int i = 0; i < 1000; i++)
                        {
                            int offset = random.Next(PayloadLength);
                            int length = random.Next(1, buffer.Length + 1);
                            int read = source.ReadAt(offset, buffer.AsSpan(0, length));
                            int expected = Math.Min(length, PayloadLength - offset);
                            if (read != expected || !buffer.AsSpan(0, read).SequenceEqual(_payload.AsSpan(offset, read)))
                            {
                                Interlocked.Increment(ref mismatches);
                            }
                        }
                    })
                )
        );

        Assert.Equal(0, mismatches);
    }

    [Fact]
    public void Dispose_ReleasesOnlyWhatTheAdapterOpened()
    {
        using var stream = new MemoryStream(_payload);
        IByteSource fromStream = ByteSource.FromStream(stream, long.MaxValue);
        fromStream.Dispose();
        Assert.True(stream.CanRead);

        IByteSource fromFile = ByteSource.FromFile(_path);
        fromFile.Dispose();
        // An exclusive open fails while any handle to the file is still open, on Linux and macOS too (flock).
        using (File.Open(_path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
        File.Delete(_path);
        Assert.False(File.Exists(_path));

        IByteSource fromMemory = ByteSource.FromMemory(_payload);
        fromMemory.Dispose();
        IByteSource fromNonSeekable = ByteSource.FromStream(new NonSeekableStream(new MemoryStream(_payload)), PayloadLength);
        fromNonSeekable.Dispose();

        byte[] buffer = new byte[1];
        foreach (IByteSource disposed in new[] { fromStream, fromFile, fromMemory, fromNonSeekable })
        {
            Assert.Throws<ObjectDisposedException>(() => disposed.ReadAt(0, buffer));
        }
    }

    private IByteSource Open(string kind) =>
        kind switch
        {
            "memory" => ByteSource.FromMemory(_payload),
            "file" => ByteSource.FromFile(_path),
            "seekable" => ByteSource.FromStream(new MemoryStream(_payload), long.MaxValue),
            _ => ByteSource.FromStream(new NonSeekableStream(new MemoryStream(_payload)), long.MaxValue),
        };

    private static byte[] Payload()
    {
        byte[] payload = new byte[PayloadLength];
        new Random(20261124).NextBytes(payload);
        return payload;
    }

    private sealed class NonSeekableStream(Stream inner) : Stream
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

        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, Math.Min(count, 997));

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    public void A_read_at_or_past_the_end_does_not_seek(int pastTheEnd)
    {
        using var stream = new EndGuardStream([1, 2, 3, 4, 5]);
        using var source = ByteSource.FromStream(stream, 1);

        Assert.Equal(0, source.ReadAt(source.Length + pastTheEnd, new byte[4]));
    }

    // Throws on any Seek or Position set at or past its length.
    private sealed class EndGuardStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override long Position
        {
            get => base.Position;
            set
            {
                if (value >= Length)
                    throw new InvalidOperationException($"Position set to {value}, at or past the end.");
                base.Position = value;
            }
        }

        public override long Seek(long offset, SeekOrigin loc)
        {
            long target = loc switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => base.Position + offset,
                _ => Length + offset,
            };
            if (target >= Length)
                throw new InvalidOperationException($"Seek to {target}, at or past the end.");
            return base.Seek(offset, loc);
        }
    }
}
