using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;

namespace Darkraise.Imaging.Tests.Fuzzing;

// The metadata module's four fuzz targets (A28), which hash and instrument the JPEG XL readers metadata shares with
// the codec (JPEG XL D2); FuzzStoreTests checks their stores and register assets.
public sealed class MetadataFuzzTargetTests
{
    [Theory]
    [InlineData("metadata-read")]
    [InlineData("metadata-rewrite")]
    [InlineData("xmp")]
    [InlineData("jxl-header")]
    public void Registered_with_their_stores(string id)
    {
        FuzzTarget? target = FuzzTargets.Find(id);
        Assert.NotNull(target);
        Assert.Contains("src/Darkraise/Imaging/Metadata", target.SourcePaths);
        Assert.Contains("src/Darkraise/Imaging/Codecs/JpegXl/Bitstream", target.SourcePaths);
        Assert.Contains("src/Darkraise/Imaging/Codecs/JpegXl/Encoding/Bitstream/JxlBitWriter.cs", target.SourcePaths);
        Assert.Contains("src/Darkraise/Imaging/Codecs/JpegXl/Container", target.SourcePaths);
        Assert.False(target.SelfTest);
        Assert.Equal($"{id}.dict", target.Dictionary);
    }

    [Theory]
    [InlineData("metadata-read")]
    [InlineData("metadata-rewrite")]
    [InlineData("jxl-header")]
    public void Instrument_the_shared_JPEG_XL_readers(string id)
    {
        FuzzTarget? target = FuzzTargets.Find(id);
        Assert.NotNull(target);
        Assert.Contains("Darkraise.Imaging.Codecs.JpegXl", target.InstrumentPrefixes);
    }
}
