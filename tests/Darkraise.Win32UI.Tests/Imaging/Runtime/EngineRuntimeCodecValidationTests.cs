using System.Collections.Immutable;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Formats;
using Xunit;

namespace Darkraise.Imaging.Tests.Runtime;

public sealed class EngineRuntimeCodecValidationTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Create_WithABadPluginList_ThrowsBeforeCreatingScratch(bool claimsABuiltInFormat)
    {
        IImageCodecPlugin[] plugins = claimsABuiltInFormat
            ? [new PngClaimingPlugin()]
            : [new FixtureCodecPlugin(), new FixtureCodecPlugin()];
        string dir = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-rt-{Guid.NewGuid():N}");
        try
        {
            Assert.Throws<ArgumentException>(() =>
                global::Darkraise.Imaging.Testing.TestEngines.Create(
                    new EngineOptions
                    {
                        ScratchDirectory = dir,
                        Codecs = plugins,
                        WorkerThreads = 1,
                        Gpu = GpuMode.Off,
                    }
                )
            );
            Assert.False(Directory.Exists(dir), "the runtime set up its scratch storage before rejecting the plug-in list");
        }
        finally
        {
            try
            {
                if (Directory.Exists(dir))
                    Directory.Delete(dir, recursive: true);
            }
            catch (IOException) { }
        }
    }

    private sealed class PngClaimingPlugin : IImageCodecPlugin
    {
        public FileFormat Format => FileFormat.Png;

        public ImmutableArray<string> Extensions { get; } = [".png"];

        public bool AdvertisesEncode => false;

        public void Decode(ReadOnlySpan<byte> file, IRasterSink sink, CancellationToken ct) => throw new NotSupportedException();
    }
}
