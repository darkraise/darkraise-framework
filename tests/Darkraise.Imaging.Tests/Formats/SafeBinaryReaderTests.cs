using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Hardening;
using Darkraise.Imaging;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class SafeBinaryReaderTests
{
    [Fact]
    public void ReadI32LE_ReadsNegativeValues()
    {
        // -2847 little-endian: 0xFFFFF4E1
        byte[] bytes = [0xE1, 0xF4, 0xFF, 0xFF];
        var reader = new SafeBinaryReader(bytes);

        Assert.Equal(-2847, reader.ReadI32LE());
        Assert.Equal(4, reader.Position);
    }

    [Fact]
    public void ReadI16LE_ReadsNegativeValues()
    {
        byte[] bytes = [0xE1, 0xF4];
        var reader = new SafeBinaryReader(bytes);

        Assert.Equal(-2847, reader.ReadI16LE());
    }

    /// <summary>
    /// The bounds check is what makes this reader safe on untrusted input, so a signed reader must
    /// inherit it rather than reaching past the end quietly.
    /// `SafeBinaryReader` is a ref struct, so it cannot be captured by a lambda passed to
    /// Assert.Throws — the throwing read runs directly in the test body instead.
    /// </summary>
    [Fact]
    public void ReadI32LE_PastTheEnd_Throws()
    {
        byte[] bytes = [0x01, 0x02];
        var reader = new SafeBinaryReader(bytes);

        var threw = false;
        try
        {
            reader.ReadI32LE();
        }
        catch (MalformedFileException)
        {
            threw = true;
        }
        Assert.True(threw);
    }
}
