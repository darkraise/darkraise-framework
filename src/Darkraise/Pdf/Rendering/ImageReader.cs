// Origin: https://pdfium.googlesource.com/pdfium/ (core/fpdfapi/page/cpdf_dib.cpp, cpdf_image.cpp, jpx_decode_conversion.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs.Jpeg2000;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Darkraise.Pdf.Color;
using Darkraise.Pdf.Filters;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Rendering;

/// <summary>Reads the images of a file.</summary>
/// <param name="file">The file.</param>
/// <param name="work">What reading counts for.</param>
/// <param name="needed">The most pixels that will be seen.</param>
/// <param name="cancellationToken">Stops the reading.</param>
internal sealed class ImageReader(PdfFile file, PdfWork work, SizeI needed, CancellationToken cancellationToken)
{
    /// <summary>Reads an image.</summary>
    /// <param name="stream">The image.</param>
    /// <param name="resources">Where the names of colour spaces are looked up.</param>
    /// <param name="isInkMask">Whether it is part of a mask that is drawn in inks.</param>
    /// <returns>The image; null when it is damaged so that nothing can be shown.</returns>
    internal PdfImage? Read(PdfStream stream, PdfDictionary resources, bool isInkMask)
    {
        try
        {
            return Read(stream, resources, isInkMask, needed, hasMask: true);
        }
        catch (FileFormatException failure) when (failure is not LimitExceededException)
        {
            return null;
        }
    }

    private PdfImage? Read(PdfStream stream, PdfDictionary? resources, bool isInkMask, SizeI most, bool hasMask)
    {
        PdfDictionary dictionary = stream.Dictionary;
        int width = dictionary.GetInt32("Width"),
            height = dictionary.GetInt32("Height"),
            bits = dictionary.GetInt32("BitsPerComponent");
        if (width is <= 0 or > PdfImage.MaxSide || height is <= 0 or > PdfImage.MaxSide || bits is < 0 or > 16)
            return null;

        PdfStreamData data = stream.Decode(work, file.Limits.MaxStreamBytes, cancellationToken);
        if (data.Bytes.IsEmpty)
            return null;
        PdfObject named = dictionary["ColorSpace"];
        bool isMask = dictionary.GetBoolean("ImageMask", false);
        if (isMask || (named is PdfNull && data.Picture != PdfPictureFilter.Jpeg2000))
        {
            ImageSamples mask = data.Picture is null
                ? new ImageSamples(data.Bytes, width, height, 1, 1)
                : ImageSamples.Unpack(data, width, height, false, most, work, MaxBytes, cancellationToken);
            bool paintsZeros = (dictionary.GetArray("Decode")?[0] as PdfNumber)?.ToInt32() is null or 0;
            // A picture without a colour space is not a mask when it says itself what its numbers are.
            if (mask.Bits == 1)
                return new PdfImage(mask, paintsZeros);
            if (isMask)
                return null;
            return ReadColors(dictionary, mask, DeviceColorSpace.OfComponents(mask.Components), isInkMask);
        }

        PdfColorSpace? space = named is PdfNull ? null : file.Colors.Find(named, resources, work, cancellationToken);
        if (space is { Family: PdfColorFamily.Pattern } || (space is null && named is not PdfNull))
            return null;
        if (named is PdfName name && DeviceColorSpace.Find(name.Value) is { } device && space!.Components != device.Components)
            space = device;

        ImageSamples samples;
        if (data.Picture is null)
        {
            if (bits is not (1 or 2 or 4 or 8 or 16))
                return null;
            samples = new ImageSamples(data.Bytes, width, height, bits, space!.Components);
        }
        else
        {
            bool isIndexed = space is { Family: PdfColorFamily.Indexed };
            samples = ImageSamples.Unpack(data, width, height, isIndexed, most, work, MaxBytes, cancellationToken);
        }

        PdfImage? inner = null;
        bool isPremultiplied = false;
        if (data.Picture == PdfPictureFilter.Jpeg2000)
        {
            int inData = dictionary.GetInt32("SMaskInData");
            if (hasMask && inData is 1 or 2 && samples.Components is 2 or 4 && samples.Space != Jp2ColourSpace.Cmyk)
            {
                inner = new PdfImage(TakeLast(samples), null, [], true, false, false);
                isPremultiplied = inData == 2;
            }

            space = GetSpace(samples, space);
            if (space is not null && space.Components > samples.Components)
                return null;
            if (space is not null && space.Components < samples.Components)
                samples = TakeFirst(samples, space.Components);
        }
        else if (space!.Components != samples.Components)
        {
            // A picture that says itself how many components it has is right.
            space = DeviceColorSpace.OfComponents(samples.Components);
        }

        PdfImage image = ReadColors(dictionary, samples, space, isInkMask);
        if (!hasMask)
            return image;
        Vector3? matte = isPremultiplied ? ReadMatte(dictionary, space) ?? Vector3.Zero : null;
        if (inner is null)
            (inner, matte) = ReadMask(dictionary, space);
        return inner is null ? image : image.WithMask(inner, matte);
    }

    private long MaxBytes => file.Limits.MaxStreamBytes;

    // The spaces of a device give way to what the picture says of itself.
    private static PdfColorSpace? GetSpace(ImageSamples samples, PdfColorSpace? space)
    {
        if (space is not null)
            return space;
        return samples.Components switch
        {
            1 or 2 => DeviceColorSpace.Gray,
            4 when samples.Space == Jp2ColourSpace.Cmyk => DeviceColorSpace.Cmyk,
            _ => DeviceColorSpace.Rgb,
        };
    }

    private static PdfImage ReadColors(PdfDictionary dictionary, ImageSamples samples, PdfColorSpace? space, bool isInkMask)
    {
        int count = samples.Components,
            highest = (1 << samples.Bits) - 1;
        var components = new ImageComponent[count];
        // A JPEG 2000 picture that says itself what its numbers are is not decoded again.
        bool isOwn = samples.Space is not null && dictionary["ColorSpace"] is PdfNull;
        PdfArray? decode = isOwn ? null : dictionary.GetArray("Decode"),
            hidden = dictionary["SMask"] is PdfNull ? dictionary.GetArray("Mask") : null;
        if (hidden is not null && hidden.Count < count * 2)
            hidden = null;
        bool isDefault = true;
        for (int i = 0; i < count; i++)
        {
            (_, float low, float high) = space!.GetComponent(i);
            if (space.Family == PdfColorFamily.Indexed)
                high = highest;
            if (decode is not null)
            {
                float first = GetNumber(decode, i * 2),
                    last = GetNumber(decode, (i * 2) + 1);
                isDefault &= first == low && last == high;
                (low, high) = (first, last);
            }

            components[i] = new ImageComponent(
                low,
                (high - low) / highest,
                hidden is null ? 0 : Math.Max((int)GetNumber(hidden, i * 2), 0),
                hidden is null ? -1 : Math.Clamp((int)GetNumber(hidden, (i * 2) + 1), 0, highest)
            );
        }

        return new PdfImage(samples, space, components, isDefault, hidden is not null, isInkMask)
        {
            Interpolates = dictionary.GetBoolean("Interpolate", false),
        };
    }

    private static float GetNumber(PdfArray array, int index) => (float)((array[index] as PdfNumber)?.Value ?? 0);

    private (PdfImage? Mask, Vector3? Matte) ReadMask(PdfDictionary dictionary, PdfColorSpace? space)
    {
        PdfObject named = dictionary["SMask"] is PdfStream soft ? soft : dictionary["Mask"];
        if (named is not PdfStream stream)
            return default;
        PdfImage? mask;
        try
        {
            // A mask is not made smaller: it may be the outline of a text over a small picture.
            var whole = new SizeI(PdfImage.MaxSide, PdfImage.MaxSide);
            mask = Read(stream, null, false, whole, hasMask: false);
        }
        catch (FileFormatException failure) when (failure is not LimitExceededException)
        {
            return default;
        }

        return (mask, ReadMatte(stream.Dictionary, space));
    }

    // The colour that a picture was laid on before it was written.
    private static Vector3? ReadMatte(PdfDictionary dictionary, PdfColorSpace? space)
    {
        if (dictionary.GetArray("Matte") is not { } matte || space is null || matte.Count != space.Components)
            return null;
        float[] color = new float[matte.Count];
        for (int i = 0; i < color.Length; i++)
            color[i] = GetNumber(matte, i);
        return PdfImage.Round(space.GetRgb(color));
    }

    private static ImageSamples TakeFirst(ImageSamples samples, int count) => Take(samples, 0, count);

    private static ImageSamples TakeLast(ImageSamples samples) => Take(samples, samples.Components - 1, 1);

    private static ImageSamples Take(ImageSamples samples, int first, int count)
    {
        ReadOnlySpan<byte> from = samples.Bytes.Span;
        byte[] taken = new byte[from.Length / samples.Components * count];
        for (int at = first, to = 0; to < taken.Length; at += samples.Components, to += count)
            from.Slice(at, count).CopyTo(taken.AsSpan(to));
        return samples with { Bytes = taken, Components = count };
    }
}
