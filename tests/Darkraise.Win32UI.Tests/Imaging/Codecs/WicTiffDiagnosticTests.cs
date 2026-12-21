using System.Globalization;
using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Formats;
using Darkraise.IO;
using Darkraise.Win32UI.Imaging;
using Darkraise.Win32UI.Imaging.Codecs;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Codecs;

// TEMPORARY: reports what WIC writes and reads back for TIFF metadata on the hosted runner. Remove after the dispatch.
public sealed class WicTiffDiagnosticTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Report_tiff_metadata_round_trip()
    {
        byte[] exif =
        [
            0x49,
            0x49,
            0x2A,
            0x00,
            0x08,
            0x00,
            0x00,
            0x00,
            0x02,
            0x00,
            0x12,
            0x01,
            0x03,
            0x00,
            0x01,
            0x00,
            0x00,
            0x00,
            0x06,
            0x00,
            0x00,
            0x00,
            0x13,
            0x02,
            0x03,
            0x00,
            0x01,
            0x00,
            0x00,
            0x00,
            0x02,
            0x00,
            0x00,
            0x00,
            0x00,
            0x00,
            0x00,
            0x00,
        ];
        byte[] xmp = Encoding.UTF8.GetBytes(
            "<?xpacket begin=\"\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?><x:xmpmeta xmlns:x=\"adobe:ns:meta/\">"
                + "<rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\"><rdf:Description rdf:about=\"\" "
                + "xmlns:xmp=\"http://ns.adobe.com/xap/1.0/\" xmp:CreatorTool=\"diag\"/></rdf:RDF></x:xmpmeta><?xpacket end=\"w\"?>"
        );
        byte[] iim = [0x1C, 0x02, 0x78, 0x00, 0x04, .. "diag"u8];
        var report = new StringBuilder($"OS {Environment.OSVersion}\n");
        foreach (WicCodec codec in new WicCodec[] { new WicTiffCodec(), new WicJpegCodec() })
        {
            foreach (
                var (label, metadata) in new[]
                {
                    ("all", new ImageMetadata(Exif: exif, Xmp: xmp, Iptc: iim)),
                    ("exif", new ImageMetadata(Exif: exif)),
                }
            )
            {
                report.Append(CultureInfo.InvariantCulture, $"== {codec.Format.Id} {label}\n");
                try
                {
                    byte[] file = Encode(codec, new EncoderOptions { Metadata = metadata });
                    Describe(report, file, codec);
                }
                catch (Exception e)
                {
                    report.Append(CultureInfo.InvariantCulture, $"  threw {e.GetType().Name}: {e.Message}\n");
                }
            }
        }
        Assert.Fail(report.ToString());
    }

    private static void Describe(StringBuilder report, byte[] file, WicCodec codec)
    {
        try
        {
            MetadataSet set = MetadataReader.Read(ByteSource.FromMemory(file), null, Ct);
            report.Append(
                CultureInfo.InvariantCulture,
                $"  portable: ifd0 [{(set.Exif is { } e ? string.Join(",", e.Ifd0.Entries.Select(x => x.Tag.ToString("X4", CultureInfo.InvariantCulture))) : "no exif")}]"
                    + $" exifIfd {set.Exif?.ExifIfd is not null} xmp {set.Xmp is not null} iptc {set.Iptc is not null}\n"
            );
        }
        catch (Exception e)
        {
            report.Append(CultureInfo.InvariantCulture, $"  portable threw {e.GetType().Name}: {e.Message}\n");
        }
        var factory = new WicFactory();
        report.Append(
            CultureInfo.InvariantCulture,
            $"  probe 0112={WicProbe.ReadUShortTag(factory, file, 0x0112)} 0213={WicProbe.ReadUShortTag(factory, file, 0x0213)}\n"
        );
        string blocks = new WicDecoder(factory).ReadFrameMetadata(
            file,
            frame =>
            {
                var text = new StringBuilder();
                if (frame is IWICMetadataBlockReader store && store.GetCount(out uint count) >= 0)
                {
                    for (uint i = 0; i < count; i++)
                    {
                        if (store.GetReaderByIndex(i, out var reader) < 0 || reader is null)
                            continue;
                        reader.GetMetadataFormat(out var format);
                        reader.GetCount(out uint items);
                        text.Append(CultureInfo.InvariantCulture, $"{format} ({items} items); ");
                    }
                }
                else
                    text.Append("no block reader");
                var read = WicMetadataBlocks.Read(frame);
                text.Append(
                    CultureInfo.InvariantCulture,
                    $"\n  blocks.Read exif {Hex(read.Exif)} xmp {read.Xmp?.Length}; iptc {WicMetadataBlocks.ReadIptc(frame)?.Length}"
                );
                return text.ToString();
            }
        );
        report.Append(CultureInfo.InvariantCulture, $"  wic blocks: {blocks}\n");
        ImageInfo info = codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, Ct);
        report.Append(
            CultureInfo.InvariantCulture,
            $"  identify exif {Hex(info.Exif)} xmp {info.Xmp?.Length} iptc {info.Iptc?.Length} orientation {info.Orientation}\n"
        );
    }

    private static string Hex(byte[]? bytes) =>
        bytes is null ? "null" : $"{bytes.Length}B {Convert.ToHexString(bytes.AsSpan(0, Math.Min(16, bytes.Length)))}";

    private static byte[] Encode(WicCodec codec, EncoderOptions options)
    {
        using var buffer = PixelBuffer.Allocate(8, 8, PixelFormat.Bgra8);
        byte[] pixels = SyntheticImage.Bgra8(8, 8, seed: 1);
        for (int y = 0; y < 8; y++)
            pixels.AsSpan(y * 32, 32).CopyTo(buffer.GetRow(0, y));
        using var output = new MemoryStream();
        codec.Encode([new EncodeFrame(buffer)], output, options, Ct);
        return output.ToArray();
    }
}
