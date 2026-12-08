using Darkraise.Games.SpaceRanger.Res.Compression;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class TokenCheckedStreamTests
{
    private static readonly byte[] Sixteen = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15];

    private static MemoryStream Inner() => new(Sixteen, writable: false);

    [Fact]
    public void Read_passes_the_inner_bytes_through()
    {
        using (var stream = new TokenCheckedStream(Inner(), CancellationToken.None))
        {
            var buffer = new byte[16];
            Assert.Equal(16, stream.Read(buffer, 0, 16));
            Assert.Equal(Sixteen, buffer);
        }

        using (var stream = new TokenCheckedStream(Inner(), CancellationToken.None))
        {
            var buffer = new byte[16];
            Assert.Equal(16, stream.Read(buffer.AsSpan()));
            Assert.Equal(Sixteen, buffer);
        }

        using (var stream = new TokenCheckedStream(Inner(), CancellationToken.None))
            Assert.Equal(0, stream.ReadByte());
    }

    [Fact]
    public void Read_checks_the_token_before_the_inner_stream()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        var inner = Inner();
        using (var stream = new TokenCheckedStream(inner, cancelled.Token))
        {
            Assert.ThrowsAny<OperationCanceledException>(() => stream.Read(new byte[16], 0, 16));
            Assert.Equal(0, inner.Position);
            Assert.ThrowsAny<OperationCanceledException>(() => stream.Read(new byte[16].AsSpan()));
            Assert.Equal(0, inner.Position);
            Assert.ThrowsAny<OperationCanceledException>(() => stream.ReadByte());
            Assert.Equal(0, inner.Position);
        }

        using var later = new CancellationTokenSource();
        var second = Inner();
        using (var stream = new TokenCheckedStream(second, later.Token))
        {
            Assert.Equal(8, stream.Read(new byte[8], 0, 8));
            later.Cancel();
            Assert.ThrowsAny<OperationCanceledException>(() => stream.Read(new byte[8], 0, 8));
            Assert.Equal(8, second.Position);
        }
    }

    [Fact]
    public void Dispose_disposes_the_inner_stream()
    {
        var inner = Inner();
        var stream = new TokenCheckedStream(inner, CancellationToken.None);

        stream.Dispose();

        Assert.False(inner.CanRead);
    }

    [Fact]
    public void Is_read_only_and_not_seekable()
    {
        using var stream = new TokenCheckedStream(Inner(), CancellationToken.None);

        Assert.True(stream.CanRead);
        Assert.False(stream.CanSeek);
        Assert.False(stream.CanWrite);
        Assert.Throws<NotSupportedException>(() => stream.Write(new byte[1], 0, 1));
        Assert.Throws<NotSupportedException>(() => stream.Seek(0, SeekOrigin.Begin));
        Assert.Throws<NotSupportedException>(() => stream.SetLength(0));
        Assert.Throws<NotSupportedException>(() => stream.Length);
        Assert.Throws<NotSupportedException>(() => stream.Position);
        Assert.Throws<NotSupportedException>(() => stream.Position = 0);
    }
}
