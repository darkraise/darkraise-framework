// Origin: https://github.com/linebender/resvg/blob/v0.45.1/crates/usvg/src/parser/image.rs
// Version: usvg 0.45.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Text;
using System.IO.Compression;
using System.Text;
using Darkraise.Graphics.Svg.Document;
using Darkraise.Graphics.Svg.Syntax;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Svg;
using Darkraise.IO;

namespace Darkraise.Graphics.Svg.Scene;

internal sealed partial class SvgConverter
{
    private readonly Dictionary<string, (SizeD Size, PixelBuffer? Pixels, SvgGroup? Document)?> _images = [];

    private void AddImage(SvgNode node, State state, SvgGroup parent)
    {
        if (node.Get("href") is not { } href || GetImage(href) is not { } image)
            return;
        double width = GetLength(node, "width", state, SvgLength.Of(image.Size.Width)),
            height = GetLength(node, "height", state, SvgLength.Of(image.Size.Height));
        bool hasWidth = node.GetLength("width") is not null,
            hasHeight = node.GetLength("height") is not null;
        if (hasWidth && !hasHeight)
            height = image.Size.Height * width / image.Size.Width;
        else if (hasHeight && !hasWidth)
            width = image.Size.Width * height / image.Size.Height;
        var area = new RectD(GetLength(node, "x", state), GetLength(node, "y", state), width, height);
        if (!area.HasArea())
            return;
        bool isVisible = node.FindValue("visibility") is not ("hidden" or "collapse");
        parent.Children.Add(CreatePicture(image, area, node.Aspect, GetSampling(node), isVisible, parent.RootTransform));
    }

    private static ImageSampling GetSampling(SvgNode node) =>
        node.FindValue("image-rendering") is "optimizeSpeed" or "crisp-edges" or "pixelated"
            ? ImageSampling.Nearest
            : ImageSampling.Linear;

    private static SvgGroup CreatePicture(
        (SizeD Size, PixelBuffer? Pixels, SvgGroup? Document) image,
        RectD area,
        SvgAspect aspect,
        ImageSampling sampling,
        bool isVisible,
        Matrix3x2D rootTransform
    )
    {
        var fit = new SvgViewBox(new RectD(0, 0, image.Size.Width, image.Size.Height), aspect);
        Matrix3x2D place = Matrix3x2D.Translation(area.X, area.Y) * fit.FitInto(area.Width, area.Height);
        var picture = new SvgPicture(image.Size, image.Pixels, image.Document) { IsVisible = isVisible, Sampling = sampling };
        var group = new SvgGroup
        {
            Transform = place,
            RootTransform = rootTransform * place,
            Children = [picture],
        };
        group.Measure();
        if (!aspect.Slice)
            return group;
        group = new SvgGroup
        {
            RootTransform = rootTransform,
            Clip = CreateClip(area),
            Children = [group],
        };
        group.Measure();
        return group;
    }

    // Only pictures inside the document are drawn: a link to anything else is left out.
    private (SizeD Size, PixelBuffer? Pixels, SvgGroup? Document)? GetImage(string href)
    {
        if (_images.TryGetValue(href, out (SizeD, PixelBuffer?, SvgGroup?)? known))
            return known;
        _work.Charge(href.Length);
        (SizeD, PixelBuffer?, SvgGroup?)? image = null;
        if (TryReadData(href, out string type, out byte[] data))
        {
            try
            {
                image = type switch
                {
                    "image/svg+xml" => ReadDocument(data),
                    "text/plain" when data.AsSpan(0, Math.Min(data.Length, 1024)).IndexOf("<svg"u8) >= 0 => ReadDocument(data),
                    _ => ReadPixels(data),
                };
            }
            // A picture that cannot be read is missing from the drawing; the rest of it is still drawn.
            catch (FileFormatException) when (!_work.IsSpent) { }
        }

        _images[href] = image;
        return image;
    }

    private (SizeD, PixelBuffer?, SvgGroup?)? ReadPixels(byte[] data)
    {
        IByteSource source = ByteSource.FromMemory(data);
        var limits = new DecodeLimits { MaxPixels = _work.PixelsLeft, MaxFrames = 1_000 };
        ImageInfo info = _options.Codecs.Identify(source, limits, cancellationToken: _work.CancellationToken);
        _work.AddPixels((long)info.Width * info.Height);
        PixelBuffer pixels = _options.Codecs.DecodeToBuffer(
            source,
            limits: limits,
            target: SvgDocument.PixelFormat,
            cancellationToken: _work.CancellationToken
        );
        _work.Keep(pixels);
        return (new SizeD(pixels.Width, pixels.Height), pixels, null);
    }

    private (SizeD, PixelBuffer?, SvgGroup?)? ReadDocument(ReadOnlyMemory<byte> data)
    {
        // A document in a picture shows no pictures of its own, so they cannot be nested without end.
        if (_options.IsPicture)
            return null;
        data = Unpack(data);
        SvgDocumentInfo info = SvgDocument.Read(data, _work.CancellationToken);
        var size = new SizeD(info.Width, info.Height);
        SvgTree tree = SvgTreeBuilder.Build(data, _work);
        return (size, null, Convert(tree, size, _options with { IsPicture = true }, _fontStore, _work));
    }

    // A document may be packed with gzip.
    private ReadOnlyMemory<byte> Unpack(ReadOnlyMemory<byte> data)
    {
        const int MaxBytes = 1 << 24;
        if (!data.Span.StartsWith((ReadOnlySpan<byte>)[0x1F, 0x8B]))
            return data;
        var unpacked = new MemoryStream();
        try
        {
            using var stream = new GZipStream(new MemoryStream(data.ToArray()), CompressionMode.Decompress);
            byte[] part = new byte[1 << 14];
            for (int read; (read = stream.Read(part)) > 0; )
            {
                _work.Charge(read);
                if (unpacked.Length + read > MaxBytes)
                    throw new ImageLimitExceededException($"A packed SVG document has more than {MaxBytes} bytes.");
                unpacked.Write(part, 0, read);
            }
        }
        catch (InvalidDataException e)
        {
            throw new MalformedFileException("A packed SVG document is damaged.", e);
        }

        return unpacked.GetBuffer().AsMemory(0, (int)unpacked.Length);
    }

    // Reads data:[type][;parameters][;base64],bytes
    private static bool TryReadData(string href, out string type, out byte[] data)
    {
        type = "";
        data = [];
        ReadOnlySpan<char> text = href.AsSpan().Trim();
        int comma = text.IndexOf(',');
        if (!text.StartsWith("data:", StringComparison.OrdinalIgnoreCase) || comma < 0)
            return false;
        ReadOnlySpan<char> header = text[5..comma].Trim(),
            body = text[(comma + 1)..];
        bool isBase64 = header.EndsWith("base64", StringComparison.OrdinalIgnoreCase);
        int parameters = header.IndexOf(';');
        type = (parameters < 0 ? header : header[..parameters]).Trim().ToString().ToLowerInvariant();
        if (type.Length == 0)
            type = "text/plain";
        byte[] bytes = Unescape(body);
        if (!isBase64)
        {
            data = bytes;
            return true;
        }

        int count = 0;
        foreach (byte value in bytes)
        {
            if (value is not ((byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n' or (byte)'\f' or (byte)'='))
                bytes[count++] = value;
        }

        int whole = count / 4 * 4;
        // The last characters may lack their padding.
        byte[] padded = new byte[(count + 3) / 4 * 4];
        bytes.AsSpan(0, count).CopyTo(padded);
        padded.AsSpan(count).Fill((byte)'=');
        if (count - whole == 1 || !Base64.IsValid(padded))
            return false;
        data = new byte[Base64.GetMaxDecodedFromUtf8Length(padded.Length)];
        Base64.DecodeFromUtf8(padded, data, out _, out int written);
        data = data[..written];
        return true;
    }

    private static byte[] Unescape(ReadOnlySpan<char> text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text.ToString());
        int count = 0;
        for (int i = 0; i < bytes.Length; i++)
        {
            byte value = bytes[i];
            if (
                value == '%'
                && i + 2 < bytes.Length
                && char.IsAsciiHexDigit((char)bytes[i + 1])
                && char.IsAsciiHexDigit((char)bytes[i + 2])
            )
            {
                value = System.Convert.ToByte(Encoding.ASCII.GetString(bytes, i + 1, 2), 16);
                i += 2;
            }

            bytes[count++] = value;
        }

        return bytes[..count];
    }
}
