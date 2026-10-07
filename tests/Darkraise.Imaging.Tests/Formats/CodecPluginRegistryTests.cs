using System.Collections.Immutable;
using Darkraise.Imaging.Formats;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class CodecPluginRegistryTests
{
    private sealed class Plugin(FileFormat format, bool encode = false) : IImageCodecPlugin
    {
        public FileFormat Format => format;
        public ImmutableArray<string> Extensions { get; } = [".x" + format.ToString().ToLowerInvariant()];
        public bool AdvertisesEncode => encode;

        public void Decode(ReadOnlySpan<byte> file, IRasterSink sink, CancellationToken ct) => throw new NotSupportedException();
    }

    [Fact]
    public void APlugin_AppearsInAll_BeforePsd()
    {
        var registry = new CodecRegistry([new Plugin(FileFormat.OpenRaster, encode: true)]);

        var formats = registry.All.Select(d => d.Format).ToList();
        int plugin = formats.IndexOf(FileFormat.OpenRaster);
        Assert.Equal(formats.IndexOf(FileFormat.Psd) - 1, plugin);
        var row = registry.All[plugin];
        Assert.True(row.CanDecode && row.CanEncode);
        Assert.Equal(CodecSource.BuiltIn, row.Source);
        Assert.NotNull(registry.PluginFor(FileFormat.OpenRaster));
    }

    [Fact]
    public void APluginCannotReplaceABuiltInCodec() =>
        Assert.Throws<ArgumentException>(() => new CodecRegistry([new Plugin(FileFormat.Png)]));

    [Fact]
    public void TwoPluginsCannotClaimOneFormat() =>
        Assert.Throws<ArgumentException>(() =>
            new CodecRegistry([new Plugin(FileFormat.OpenRaster), new Plugin(FileFormat.OpenRaster)])
        );

    [Fact]
    public void AFormatWithNoPlugin_HasNone() => Assert.Null(new CodecRegistry().PluginFor(FileFormat.OpenRaster));

    [Fact]
    public void APluginForANamedFormat_DefaultsItsIdToThatFormatsName_AndNeverProbes()
    {
        IImageCodecPlugin plugin = new Plugin(FileFormat.OpenRaster);

        Assert.Equal("openraster", plugin.FormatId);
        Assert.False(plugin.Probe("ORA!"u8, ".ora"));
    }

    [Fact]
    public void AProbeResultAndADescriptor_CarryNoPluginId_UnlessOneIsGiven()
    {
        Assert.Null(new ProbeResult(FileFormat.Png, CodecSource.WicInbox, NeedsDevelop: false).PluginId);
        Assert.Null(new CodecDescriptor(FileFormat.Png, [".png"], true, true, CodecSource.WicInbox).PluginId);
        Assert.Equal("gi", new ProbeResult(FileFormat.Plugin, CodecSource.BuiltIn, false, "gi").PluginId);
        Assert.Equal("gi", new CodecDescriptor(FileFormat.Plugin, [".gi"], true, false, CodecSource.BuiltIn, "gi").PluginId);
    }
}
