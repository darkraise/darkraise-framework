using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;

namespace Darkraise.Imaging.Tests.Fuzzing;

// The metadata module's four fuzz targets (A28); FuzzStoreTests checks their stores and register assets.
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
        Assert.False(target.SelfTest);
        Assert.Equal($"{id}.dict", target.Dictionary);
    }
}
