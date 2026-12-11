using System.Text;
using Darkraise.Benchmarks;

namespace Darkraise.Tests.Benchmarks;

public sealed class ChecksumTests
{
    [Fact]
    public void OfBytes_is_the_fnv1a_of_the_bytes()
    {
        byte[] abc = Encoding.ASCII.GetBytes("abc");

        string span = Checksum.OfBytes(abc.AsSpan());

        Assert.Equal("e71fa2190541574b", span);
        Assert.Equal(Checksum.OfBytes(new ReadOnlyMemory<byte>[] { abc }), span);
        Assert.NotEqual(span, Checksum.OfBytes(Encoding.ASCII.GetBytes("abd").AsSpan()));
    }
}
