using Darkraise.Imaging.Codecs.Jpeg;

namespace Darkraise.Imaging.Codecs.Tiff;

// D9: one JPEG strip or tile as one stream the JPEG decoder reads. The page's JPEGTables segments come first, then the
// segment's own: libjpeg reads the tables as their own stream and then the segment, so what the segment's SOI resets
// (the restart interval and the arithmetic conditioning) is dropped from the tables, and every APPn before the first
// scan is removed. Three components get one APP14, transform 1 for chunky YCbCr and 0 otherwise, so the photometric tag
// and not the stream decides the colour space; four get none, so their samples stay as stored. The frame is checked
// before the decode, because a progressive stream allocates its whole image before the sink learns its size.
internal static class TiffJpegStream
{
    private const int Soi = 0xD8;
    private const int Eoi = 0xD9;
    private const int Sos = 0xDA;
    private const int Dri = 0xDD;
    private const int Dac = 0xCC;

    // Decodes segment into the first height rows of rowBytes each of rows, as the JPEG decoder gives its samples (8 or 16 bits).
    // A frame narrower or shorter than the segment leaves zero samples, and the page's last strip may hold a frame as
    // tall as a whole strip, which is cropped; either, and a stream the JPEG decoder finds damaged, gives the text
    // returned for the page's warning. rows is cleared first.
    public static string? Decode(
        ReadOnlySpan<byte> segment,
        byte[]? tables,
        TiffPage page,
        int width,
        int height,
        bool lastStrip,
        byte[] rows,
        int rowBytes,
        DecodeLimits limits,
        TiffBudget budget,
        string name,
        CancellationToken cancellationToken
    )
    {
        int components = page.Planar ? 1 : page.SamplesPerPixel;
        byte[] stream = Build(segment, tables, components, page.JpegRgb, name);
        DecodeLimits frameLimits = limits with
        {
            MaxWidth = Math.Max(limits.MaxWidth, width),
            MaxHeight = Math.Max(limits.MaxHeight, height),
            MaxPixels = Math.Max(limits.MaxPixels, (long)width * height),
        };
        JpegHeaders headers = JpegMarkerReader.ReadHeaders(
            new JpegInput(stream),
            frameLimits,
            stopAtFirstSos: true,
            cancellationToken
        );
        JpegFrame frame = headers.Frame;
        if (frame.Components.Length != components || (page.JpegRgb && components != 3))
        {
            throw new MalformedFileException(
                $"{name}: its JPEG stream has {frame.Components.Length} components, and the page needs {(page.JpegRgb ? 3 : components)}."
            );
        }

        if (frame.Precision != page.BitsPerSample)
        {
            throw new MalformedFileException(
                $"{name}: its JPEG stream has {frame.Precision}-bit samples, and the page has {page.BitsPerSample}."
            );
        }

        bool tall = lastStrip && frame.Width == width && frame.Height > height && frame.Height <= page.SegmentHeight;
        if ((frame.Width > width || frame.Height > height) && !tall)
        {
            throw new MalformedFileException(
                $"{name}: its JPEG frame of {frame.Width}x{frame.Height} pixels is larger than the {width}x{height} it holds."
            );
        }

        // The decoder checks a whole-segment store against the whole MaxDecompressedBytes, and holds it beside the page's
        // rows, which the page's charge took, so it must fit what the call has left.
        budget.Hold(WholeSegmentStore(headers), $"{name}: its JPEG stream's whole-segment store");
        rows.AsSpan(0, height * rowBytes).Clear();
        var sink = new RowSink(rows, rowBytes, height);
        ImageInfo info = JpegDecoder.Decode(stream, new DecodeRequest { Limits = frameLimits }, sink, cancellationToken);
        if (info.Warnings.Count > 0)
        {
            return $"{name}: {info.Warnings[0].Message}";
        }

        if (tall)
        {
            return $"{name}: its JPEG frame is {frame.Height} rows tall, more than the {height} rows left in the page, and is cropped";
        }

        return frame.Width < width || frame.Height < height
            ? $"{name}: its JPEG frame of {frame.Width}x{frame.Height} pixels is smaller than the {width}x{height} it holds; the rest is zero samples"
            : null;
    }

    // What JpegSampleStore.Create allocates for a lossless frame and JpegCoefficientStore.WholeImage for a multi-scan
    // one (progressive, or a first scan without every component); a single-scan stream streams its rows.
    private static long WholeSegmentStore(JpegHeaders headers)
    {
        JpegFrame frame = headers.Frame;
        long bytes = 0;
        if (frame.Lossless)
        {
            foreach (JpegComponent component in frame.Components)
            {
                bytes += (long)component.BlocksPerLine * component.BlockRows * sizeof(ushort);
            }

            return bytes;
        }

        if (!frame.Progressive && headers.FirstScan.Components.Length == frame.Components.Length)
        {
            return 0;
        }

        foreach (JpegComponent component in frame.Components)
        {
            long blocks = Math.Max(frame.McusPerLine * component.H, component.BlocksPerLine);
            bytes += blocks * frame.McuRows * component.V * 64 * sizeof(short);
        }

        return bytes;
    }

    private static byte[] Build(ReadOnlySpan<byte> segment, byte[]? tables, int components, bool ycbcr, string name)
    {
        if (segment.Length < 2 || segment[0] != 0xFF || segment[1] != Soi)
        {
            throw new MalformedFileException($"{name} does not start a JPEG stream.");
        }

        var output = new List<byte>(segment.Length + (tables?.Length ?? 0) + 16) { 0xFF, Soi };
        if (components == 3)
        {
            output.AddRange([0xFF, 0xEE, 0x00, 0x0E, (byte)'A', (byte)'d', (byte)'o', (byte)'b', (byte)'e', 0x00, 0x64]);
            output.AddRange([0x00, 0x00, 0x00, 0x00, (byte)(ycbcr ? 1 : 0)]);
        }

        if (tables is not null)
        {
            CopyTables(tables, output, name);
        }

        CopySegment(segment, output);
        return [.. output];
    }

    // A tables-only stream, as libjpeg reads JPEGTables: SOI, then marker segments to the EOI or the end of the bytes.
    private static void CopyTables(byte[] tables, List<byte> output, string name)
    {
        if (tables.Length < 2 || tables[0] != 0xFF || tables[1] != Soi)
        {
            throw new MalformedFileException($"{name}: JPEGTables does not start a JPEG stream.");
        }

        int at = 2;
        while (NextMarker(tables, ref at) is int marker && marker != Eoi)
        {
            if (marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or Dac) || marker == Sos)
            {
                throw new MalformedFileException($"{name}: JPEGTables holds an image, not only tables.");
            }

            int end = SegmentEnd(tables, at, marker);
            if (end > tables.Length)
            {
                throw new MalformedFileException($"{name}: JPEGTables ends inside a marker segment.");
            }

            if (!IsApp(marker) && marker is not (Dri or Dac))
            {
                output.AddRange(tables.AsSpan(at - 2, end - at + 2));
            }

            at = end;
        }
    }

    // The segment after its SOI, without its APPn segments before the first scan, wherever they sit: the bytes before
    // each marker, fill bytes and anything that is not a marker, are kept as stored, so the decoder skips them as libjpeg
    // does, except the fill bytes right before a removed segment, which would join a stray byte after it into a marker;
    // from the first scan on, everything as stored.
    private static void CopySegment(ReadOnlySpan<byte> segment, List<byte> output)
    {
        int at = 2;
        while (true)
        {
            int start = at;
            if (NextMarker(segment, ref at) is not int marker)
            {
                output.AddRange(segment[start..]);
                return;
            }

            ReadOnlySpan<byte> before = segment[start..(at - 2)];
            output.AddRange(IsApp(marker) ? before.TrimEnd((byte)0xFF) : before);
            if (marker is Sos or Eoi)
            {
                output.AddRange(segment[(at - 2)..]);
                return;
            }

            int end = Math.Min(SegmentEnd(segment, at, marker), segment.Length);
            if (!IsApp(marker))
            {
                output.AddRange(segment[(at - 2)..end]);
            }

            at = end;
        }
    }

    // The next marker code from at, past fill bytes and anything that is not a marker (libjpeg skips it with a
    // warning); at is left after the code. Null at the end of the bytes.
    private static int? NextMarker(ReadOnlySpan<byte> bytes, ref int at)
    {
        while (at + 1 < bytes.Length)
        {
            if (bytes[at] != 0xFF || bytes[at + 1] is 0xFF or 0)
            {
                at++;
                continue;
            }

            at += 2;
            return bytes[at - 1];
        }

        return null;
    }

    // Where a marker segment ends, from the byte after its code: standalone markers have no length.
    private static int SegmentEnd(ReadOnlySpan<byte> bytes, int at, int marker)
    {
        if (marker is Soi or Eoi or 0x01 or >= 0xD0 and <= 0xD7)
        {
            return at;
        }

        return at + 1 < bytes.Length ? at + ((bytes[at] << 8) | bytes[at + 1]) : int.MaxValue;
    }

    private static bool IsApp(int marker) => marker is >= 0xE0 and <= 0xEF;

    // The decoder's rows, kept up to the segment's width and height.
    private sealed class RowSink(byte[] rows, int rowBytes, int height) : IPixelSink
    {
        private int _keep;

        public void Begin(ImageHeader header) => _keep = Math.Min(header.Extent.Width * header.Format.BytesPerPixel(0), rowBytes);

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> source, int stride)
        {
            for (int r = 0; r < rowCount && y + r < height; r++)
            {
                source.Slice(r * stride, _keep).CopyTo(rows.AsSpan((y + r) * rowBytes, _keep));
            }
        }
    }
}
