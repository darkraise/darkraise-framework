using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging.Formats.WebP;
using Darkraise.Imaging.Primitives;
using Xunit;
using static Darkraise.Imaging.Tests.Formats.WebP.RiffKit;

namespace Darkraise.Imaging.Tests.Formats.WebP;

public sealed class WebPRiffMappingTests
{
    [Fact]
    public void Rifx_and_rf64_stay_malformed()
    {
        byte[] still = Vp8lStill(new byte[4 * 4 * 4], new SizeI(4, 4));
        foreach (string magic in new[] { "RIFX", "RF64" })
        {
            byte[] other = [.. still];
            Encoding.ASCII.GetBytes(magic).CopyTo(other, 0);
            var refused = Assert.Throws<MalformedFileException>(() => WebPContainer.Read(other));
            Assert.Equal("The file is not a RIFF/WEBP file.", refused.Message);
        }

        byte[] past = [.. still];
        BinaryPrimitives.WriteUInt32LittleEndian(past.AsSpan(4), (uint)(past.Length - 8 + 1));
        var truncated = Assert.Throws<MalformedFileException>(() => WebPContainer.Read(past));
        Assert.Equal("The WebP RIFF size runs past the end of the file.", truncated.Message);
    }
}
