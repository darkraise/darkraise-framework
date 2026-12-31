using System.Diagnostics;
using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif.Container;
using Darkraise.Imaging.Codecs.Heif.Writing;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Darkraise.IO.Containers;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

public sealed class AvifContainerTests
{
    private static readonly ContainerLimits Limits = new(8, 8, 1 << 24, 1 << 26);

    // Profile 0, level 0, 8-bit 4:2:0 and 4:0:0 configuration records without configOBUs, as libavif writes them.
    private static readonly byte[] ColourConfig = [0x81, 0x00, 0x0C, 0x00];
    private static readonly byte[] AlphaConfig = [0x81, 0x00, 0x1C, 0x00];

    private static readonly byte[] ColourPayload = [0x12, 0x00, 0x0A, 0x0B, 0x01, 0x02, 0x03, 0x04];
    private static readonly byte[] AlphaPayload = [0x12, 0x00, 0x0A, 0x05, 0x09, 0x08, 0x07];
    private static readonly byte[] Exif = [.. "MM\0*"u8, 0, 0, 0, 8, 0, 0];
    private static readonly byte[] Xmp = Encoding.UTF8.GetBytes("<x:xmpmeta xmlns:x='adobe:ns:meta/'/>");
    private static readonly byte[] Icc = [.. Enumerable.Range(0, 40).Select(i => (byte)(i * 7))];

    [Fact]
    public void Still_box_layout()
    {
        byte[] file = Write(
            new AvifItem(ColourPayload, ColourConfig, new SizeI(64, 48), 8, 3),
            new AvifItem(AlphaPayload, AlphaConfig, new SizeI(64, 48), 8, 1),
            Exif,
            Xmp,
            Icc,
            new HeifColourBox(2, 2, 6, true)
        );

        using IByteSource source = ByteSource.FromMemory(file);
        IsoBmffReader reader = IsoBmffReader.Open(source, Limits);
        IReadOnlyList<IsoBox> top = reader.TopLevel();
        Assert.Equal(["ftyp", "meta", "mdat"], top.Select(b => b.TypeName));
        Assert.Equal(file.Length, top[^1].Offset + top[^1].Size);

        byte[] ftyp = reader.ReadPayload(top[0]);
        Assert.Equal("avif", Encoding.ASCII.GetString(ftyp, 0, 4));
        Assert.Equal(0, ftyp[4] | ftyp[5] | ftyp[6] | ftyp[7]);
        Assert.Equal(["avif", "mif1", "miaf", "MA1B"], Brands(ftyp));

        IsoBox meta = top[1];
        Assert.Equal(((byte)0, 0u), reader.ReadFullBoxHeader(meta));
        IReadOnlyList<IsoBox> metaChildren = reader.Children(meta, skipPayloadBytes: 4);
        Assert.Equal(["hdlr", "pitm", "iloc", "iinf", "iref", "iprp"], metaChildren.Select(b => b.TypeName));
        Assert.Equal("pict", Encoding.ASCII.GetString(reader.ReadPayload(metaChildren[0]), 8, 4));
        byte[] iloc = reader.ReadPayload(metaChildren[2]);
        Assert.Equal([0, 0, 0, 0, 0x44, 0x00, 0x00, 0x04], iloc[..8]);

        IsoBox iprp = metaChildren[5];
        IReadOnlyList<IsoBox> iprpChildren = reader.Children(iprp);
        Assert.Equal(["ipco", "ipma"], iprpChildren.Select(b => b.TypeName));
        Assert.Equal(
            ["ispe", "pixi", "av1C", "colr", "colr", "pixi", "av1C", "auxC"],
            reader.Children(iprpChildren[0]).Select(b => b.TypeName)
        );

        HeifMeta heif = HeifMeta.Read(reader, meta);
        Assert.Equal(1u, heif.PrimaryItemId);
        Assert.Equal(
            [(1u, "av01", "Color"), (2u, "av01", "Alpha"), (3u, "Exif", "Exif"), (4u, "mime", "XMP")],
            heif.Items.Select(i => (i.Id, i.Type, i.Name))
        );
        Assert.Equal("application/rdf+xml", heif.Find(4)!.ContentType);
        Assert.All(heif.Items, i => Assert.False(i.Hidden));
        Assert.Empty(heif.Find(1)!.References);
        Assert.Equal(("auxl", 1u), Reference(heif.Find(2)!));
        Assert.Equal(("cdsc", 1u), Reference(heif.Find(3)!));
        Assert.Equal(("cdsc", 1u), Reference(heif.Find(4)!));

        HeifItem colour = heif.Find(1)!;
        Assert.Equal([1, 2, 3, 4, 5], colour.Properties.Select(p => p.Index));
        Assert.Equal([false, false, true, false, false], colour.Properties.Select(p => p.Essential));
        Assert.Equal(new HeifIspe(64, 48), colour.Properties[0].Property);
        Assert.Equal([8, 8, 8], ((HeifPixi)colour.Properties[1].Property).BitsPerChannel);
        Assert.Equal(ColourConfig, reader.ReadPayload(((HeifOtherProperty)colour.Properties[2].Property).Box));
        var profile = (HeifColrIcc)colour.Properties[3].Property;
        Assert.Equal("prof", profile.Type);
        Assert.Equal(Icc, profile.Profile);
        Assert.Equal(new HeifColrNclx(2, 2, 6, true), colour.Properties[4].Property);

        HeifItem alpha = heif.Find(2)!;
        Assert.Equal([1, 6, 7, 8], alpha.Properties.Select(p => p.Index));
        Assert.Equal([false, false, true, false], alpha.Properties.Select(p => p.Essential));
        Assert.Equal([8], ((HeifPixi)alpha.Properties[1].Property).BitsPerChannel);
        Assert.Equal(AlphaConfig, reader.ReadPayload(((HeifOtherProperty)alpha.Properties[2].Property).Box));
        var auxiliary = (HeifAuxC)alpha.Properties[3].Property;
        Assert.Equal("urn:mpeg:mpegB:cicp:systems:auxiliary:alpha", auxiliary.AuxType);
        Assert.Empty(auxiliary.Subtype);
        Assert.Empty(heif.Find(3)!.Properties);
        Assert.Empty(heif.Find(4)!.Properties);

        Assert.Equal(ColourPayload, heif.ReadItemData(colour));
        Assert.Equal(AlphaPayload, heif.ReadItemData(alpha));
        Assert.Equal([0, 0, 0, 0, .. Exif], heif.ReadItemData(heif.Find(3)!));
        Assert.Equal(Xmp, heif.ReadItemData(heif.Find(4)!));

        // libavif packs mdat as metadata, then alpha, then colour.
        long[] starts = [.. new uint[] { 3, 4, 2, 1 }.Select(id => Assert.Single(heif.Find(id)!.Extents).Offset)];
        Assert.Equal(top[2].PayloadOffset, starts[0]);
        for (int i = 1; i < starts.Length; i++)
            Assert.True(starts[i] > starts[i - 1], $"mdat chunk {i} at {starts[i]} is not after {starts[i - 1]}");
    }

    [Fact]
    public void Exif_payload_points_at_the_tiff_header()
    {
        byte[] exif = [.. "Exif\0\0"u8, .. Exif];

        byte[] file = Write(
            new AvifItem(ColourPayload, ColourConfig, new SizeI(64, 48), 8, 3),
            null,
            exif,
            null,
            null,
            new HeifColourBox(1, 13, 6, true)
        );

        HeifMeta heif = Read(file, out _);
        Assert.Equal([(1u, "av01"), (2u, "Exif")], heif.Items.Select(i => (i.Id, i.Type)));
        Assert.Equal([0, 0, 0, 6, .. exif], heif.ReadItemData(heif.Find(2)!));
        Assert.Throws<ArgumentException>(() =>
            Write(
                new AvifItem(ColourPayload, ColourConfig, new SizeI(64, 48), 8, 3),
                null,
                [1, 2, 3, 4, 5, 6],
                null,
                null,
                new HeifColourBox(1, 13, 6, true)
            )
        );
    }

    [Fact]
    public void Identical_chunks_are_written_once()
    {
        byte[] file = Write(
            new AvifItem(ColourPayload, ColourConfig, new SizeI(16, 16), 8, 1),
            new AvifItem(ColourPayload, ColourConfig, new SizeI(16, 16), 8, 1),
            null,
            null,
            null,
            new HeifColourBox(1, 13, 6, true)
        );

        HeifMeta heif = Read(file, out IsoBmffReader reader);
        Assert.Equal(ColourPayload.Length, reader.TopLevel()[2].PayloadSize);
        Assert.Equal(heif.Find(1)!.Extents[0], heif.Find(2)!.Extents[0]);
        // Gray colour and alpha share ispe, pixi and av1C.
        Assert.Equal([1, 2, 3], heif.Find(2)!.Properties.Take(3).Select(p => p.Index));
    }

    [Theory]
    [InlineData(new byte[] { 0x81, 0x00, 0x0C, 0x00 }, 8, "MA1B")]
    [InlineData(new byte[] { 0x81, 0x00, 0x4C, 0x00 }, 10, "MA1B")]
    [InlineData(new byte[] { 0x81, 0x20, 0x00, 0x00 }, 8, "MA1A")]
    [InlineData(new byte[] { 0x81, 0x20, 0x40, 0x00 }, 10, "MA1A")]
    [InlineData(new byte[] { 0x81, 0x40, 0x60, 0x00 }, 12, null)]
    [InlineData(new byte[] { 0x81, 0x40, 0x08, 0x00 }, 8, null)]
    [InlineData(new byte[] { 0x81, 0x00, 0x1C, 0x00 }, 8, null)]
    public void Brands_follow_depth_and_layout(byte[] config, int depth, string? brand)
    {
        byte[] file = Write(
            new AvifItem(ColourPayload, config, new SizeI(8, 8), depth, (config[2] & 0x10) != 0 ? 1 : 3),
            null,
            null,
            null,
            null,
            new HeifColourBox(1, 13, 6, true)
        );

        using IByteSource source = ByteSource.FromMemory(file);
        IsoBmffReader reader = IsoBmffReader.Open(source, Limits);
        string[] expected = brand is null ? ["avif", "mif1", "miaf"] : ["avif", "mif1", "miaf", brand];
        Assert.Equal(expected, Brands(reader.ReadPayload(reader.TopLevel()[0])));
    }

    [Fact]
    public void Matches_libavif_layout()
    {
        string? tool = ReferenceTool();
        if (tool is null)
            Assert.Skip("the AVIF references are not built (python3 tools/conformance/avif_build.py)");

        string directory = Directory.CreateTempSubdirectory("darkraise-avif-layout-").FullName;
        try
        {
            string png = Path.Combine(directory, "source.png");
            string avif = Path.Combine(directory, "avifenc.avif");
            File.WriteAllBytes(png, SourcePng());
            Run(
                tool,
                [
                    "avifenc",
                    png,
                    "--speed",
                    "9",
                    "--quality",
                    "60",
                    "--depth",
                    "8",
                    "--yuv",
                    "420",
                    "--matrix",
                    "bt601",
                    "--range",
                    "full",
                    "--out",
                    avif,
                ]
            );
            byte[] expected = File.ReadAllBytes(avif);

            HeifMeta heif = Read(expected, out IsoBmffReader reader);
            HeifItem colour = heif.Find(heif.PrimaryItemId)!;
            HeifItem alpha = Assert.Single(heif.Items, i => i.References.Any(r => r.Type == "auxl"));
            var nclx = colour.Properties.Select(p => p.Property).OfType<HeifColrNclx>().Single();

            byte[] ours = Write(
                Item(heif, reader, colour),
                Item(heif, reader, alpha),
                null,
                null,
                null,
                new HeifColourBox(nclx.Primaries, nclx.Transfer, nclx.Matrix, nclx.FullRange)
            );

            Assert.Equal(Convert.ToHexStringLower(expected), Convert.ToHexStringLower(ours));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static byte[] Write(AvifItem colour, AvifItem? alpha, byte[]? exif, byte[]? xmp, byte[]? icc, HeifColourBox nclx)
    {
        using var output = new MemoryStream();
        AvifStillWriter.Write(output, colour, alpha, exif, xmp, icc, nclx);
        return output.ToArray();
    }

    private static HeifMeta Read(byte[] file, out IsoBmffReader reader)
    {
        reader = IsoBmffReader.Open(ByteSource.FromMemory(file), Limits);
        return HeifMeta.Read(reader, reader.TopLevel().Single(b => b.TypeName == "meta"));
    }

    private static AvifItem Item(HeifMeta heif, IsoBmffReader reader, HeifItem item)
    {
        HeifProperty[] properties = [.. item.Properties.Select(p => p.Property)];
        var ispe = properties.OfType<HeifIspe>().Single();
        var pixi = properties.OfType<HeifPixi>().Single();
        IsoBox config = properties.OfType<HeifOtherProperty>().Single(p => p.Box.TypeName == "av1C").Box;
        return new AvifItem(
            heif.ReadItemData(item),
            reader.ReadPayload(config),
            new SizeI((int)ispe.Width, (int)ispe.Height),
            pixi.BitsPerChannel[0],
            pixi.BitsPerChannel.Count
        );
    }

    private static string[] Brands(byte[] ftyp) =>
        [.. Enumerable.Range(0, (ftyp.Length - 8) / 4).Select(i => Encoding.ASCII.GetString(ftyp, 8 + (i * 4), 4))];

    private static (string Type, uint To) Reference(HeifItem item)
    {
        HeifReference reference = Assert.Single(item.References);
        return (reference.Type, Assert.Single(reference.To));
    }

    // A 64x48 RGBA gradient whose alpha varies, so avifenc keeps an alpha item.
    private static byte[] SourcePng()
    {
        using PixelBuffer buffer = PixelBuffer.Allocate(64, 48, PixelFormat.Rgba8);
        for (int y = 0; y < 48; y++)
        {
            Span<byte> row = buffer.GetRow(0, y);
            for (int x = 0; x < 64; x++)
            {
                row[(x * 4) + 0] = (byte)(x * 4);
                row[(x * 4) + 1] = (byte)(y * 5);
                row[(x * 4) + 2] = (byte)((x + y) * 2);
                row[(x * 4) + 3] = (byte)(255 - (x * 3));
            }
        }

        using var png = new MemoryStream();
        new PngCodec().Encode([new EncodeFrame(buffer)], png, new PngEncoderOptions(), CancellationToken.None);
        return png.ToArray();
    }

    internal static string? ReferenceTool()
    {
        string root = Darkraise.Tests.Testing.Census.CallSiteCensus.RepositoryRoot();
        try
        {
            string output = Run("python3", [Path.Combine(root, "tools", "conformance", "avif_build.py"), "--check"]);
            string path = output.Trim().Split('\n')[^1].Trim();
            return File.Exists(path) ? path : null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    internal static string Run(string program, string[] arguments)
    {
        var start = new ProcessStartInfo(program)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        using Process process = Process.Start(start)!;
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(120_000))
        {
            process.Kill(entireProcessTree: true);
            throw new InvalidOperationException($"{program} did not finish in 120 s.");
        }

        if (process.ExitCode != 0)
            throw new InvalidOperationException($"{program} exited {process.ExitCode}: {stderr.Result}");
        return stdout.Result;
    }
}
