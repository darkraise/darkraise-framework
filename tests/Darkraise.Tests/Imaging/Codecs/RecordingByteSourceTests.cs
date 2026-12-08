using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs;

public sealed class RecordingByteSourceTests
{
    [Fact]
    public void Records_every_read()
    {
        byte[] bytes = [.. Enumerable.Range(0, 100).Select(i => (byte)(i + 1))];
        using var source = new RecordingByteSource(ByteSource.FromMemory(bytes));
        byte[] head = new byte[5];
        byte[] tail = new byte[20];

        int first = source.ReadAt(10, head);
        int second = source.ReadAt(90, tail);

        Assert.Equal(100, source.Length);
        Assert.Equal(5, first);
        Assert.Equal(10, second);
        Assert.Equal(bytes[10..15], head);
        Assert.Equal(bytes[90..], tail[..10]);
        Assert.Equal([(10L, 5), (90L, 20)], source.Reads);
    }
}
