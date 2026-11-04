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

    private sealed class PluginFormatPlugin(string id) : IImageCodecPlugin
    {
        public FileFormat Format => FileFormat.Plugin;
        public string FormatId => id;
        public ImmutableArray<string> Extensions { get; } = ["." + id];
        public bool AdvertisesEncode => false;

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
        Assert.Equal(CodecSource.Plugin, row.Source);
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

    [Fact]
    public void TwoPluginFormatPlugins_WithDifferentIds_AreAccepted_AndListedApart()
    {
        var gi = new PluginFormatPlugin("gi");
        var ktex = new PluginFormatPlugin("ktex");
        var registry = new CodecRegistry([gi, ktex]);

        var rows = registry.All.Where(d => d.Format == FileFormat.Plugin).ToList();
        Assert.Equal(new[] { "gi", "ktex" }, rows.Select(d => d.PluginId));
        Assert.Equal(new[] { ".gi" }, rows[0].Extensions);
        Assert.All(rows, d => Assert.True(d.CanDecode && !d.CanEncode && d.Source == CodecSource.Plugin));
        Assert.Equal(
            registry.All.ToList().FindIndex(d => d.Format == FileFormat.Psd) - 1,
            registry.All.ToList().IndexOf(rows[1])
        );
        Assert.All(registry.All.Where(d => d.Format != FileFormat.Plugin), d => Assert.Null(d.PluginId));

        Assert.Same(ktex, registry.PluginFor(FileFormat.Plugin, "ktex"));
        Assert.Same(gi, registry.PluginFor(FileFormat.Plugin, "gi"));
        Assert.Null(registry.PluginFor(FileFormat.Plugin, "nope"));
        Assert.Null(registry.PluginFor(FileFormat.Plugin));
    }

    [Fact]
    public void ANamedFormatPlugin_IsStillFoundByItsFormat_WhateverIdIsAsked()
    {
        var plugin = new Plugin(FileFormat.OpenRaster);
        var registry = new CodecRegistry([plugin]);

        Assert.Same(plugin, registry.PluginFor(FileFormat.OpenRaster));
        Assert.Same(plugin, registry.PluginFor(FileFormat.OpenRaster, "ignored"));
    }

    [Fact]
    public void TwoPluginsCannotShareAFormatId() =>
        Assert.Throws<ArgumentException>(() => new CodecRegistry([new PluginFormatPlugin("gi"), new PluginFormatPlugin("gi")]));

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void APluginFormatPlugin_NeedsAFormatId(string id) =>
        Assert.Throws<ArgumentException>(() => new CodecRegistry([new PluginFormatPlugin(id)]));

    [Theory]
    [InlineData("png")]
    [InlineData("WebP")]
    [InlineData("cameraraw")]
    [InlineData("plugin")]
    public void APluginFormatPlugin_CannotTakeAKnownFormatsName(string id) =>
        Assert.Throws<ArgumentException>(() => new CodecRegistry([new PluginFormatPlugin(id)]));

    [Fact]
    public void APluginFormatPlugin_AndANamedFormatPlugin_Coexist()
    {
        var registry = new CodecRegistry([new Plugin(FileFormat.OpenRaster), new PluginFormatPlugin("gi")]);

        Assert.NotNull(registry.PluginFor(FileFormat.OpenRaster));
        Assert.NotNull(registry.PluginFor(FileFormat.Plugin, "gi"));
    }

    [Fact]
    public void AWebPPlugin_EncodesOnlyWhenTheHostSuppliesAWebPEncoder_WhateverItAdvertises()
    {
        var advertising = new CodecRegistry([new Plugin(FileFormat.WebP, encode: true)]).All.Single(d =>
            d.Format == FileFormat.WebP
        );
        var silentWithEncoder = new CodecRegistry([new Plugin(FileFormat.WebP)], null, webPEncoderAvailable: true).All.Single(d =>
            d.Format == FileFormat.WebP
        );

        Assert.True(advertising.CanDecode);
        Assert.False(advertising.CanEncode);
        Assert.True(silentWithEncoder.CanDecode && silentWithEncoder.CanEncode);
    }

    [Fact]
    public void AWebPEncoderWithNoWebPPlugin_AddsNoRow()
    {
        var registry = new CodecRegistry([], null, webPEncoderAvailable: true);

        Assert.DoesNotContain(registry.All, d => d.Format == FileFormat.WebP);
    }

    [Fact]
    public void ANonWebPPlugin_KeepsItsOwnEncodeFlag_WhateverTheWebPFlagSays()
    {
        var registry = new CodecRegistry([new Plugin(FileFormat.OpenRaster, encode: true)], null, webPEncoderAvailable: false);

        Assert.True(registry.All.Single(d => d.Format == FileFormat.OpenRaster).CanEncode);
    }
}
