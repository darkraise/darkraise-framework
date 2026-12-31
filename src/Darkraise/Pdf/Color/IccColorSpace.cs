// Origin: https://pdfium.googlesource.com/pdfium/ (core/fpdfapi/page/cpdf_colorspace.cpp, cpdf_iccprofile.cpp, core/fxcodec/icc/icc_transform.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Pdf.Color;

/// <summary>Colours that an ICC profile describes.</summary>
internal sealed class IccColorSpace : PdfColorSpace
{
    private readonly ColorTransform? _transform;
    private readonly PdfColorSpace? _alternate;

    private IccColorSpace(int components, ColorTransform? transform, PdfColorSpace? alternate)
        : base(PdfColorFamily.IccBased, components)
    {
        _transform = transform;
        _alternate = alternate;
    }

    /// <summary>Whether the colours are those of a screen already.</summary>
    internal bool IsSrgb => _transform is null && _alternate is null;

    internal override bool IsNormal => _alternate?.IsNormal ?? true;

    internal override long Cost => _alternate?.Cost ?? 1;

    /// <summary>Reads a profile.</summary>
    /// <param name="profile">The bytes of the profile.</param>
    /// <param name="components">How many components the file says it has: 1, 3 or 4.</param>
    /// <param name="findAlternate">Finds the space to use when the profile cannot be.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    internal static IccColorSpace Read(
        ReadOnlyMemory<byte> profile,
        int components,
        Func<PdfColorSpace> findAlternate,
        CancellationToken cancellationToken
    )
    {
        if (components == 3 && IsSrgbProfile(profile.Span))
            return new IccColorSpace(3, null, null);
        return CreateTransform(profile, components, cancellationToken) is { } transform
            ? new IccColorSpace(components, transform, null)
            : new IccColorSpace(components, null, findAlternate());
    }

    internal override bool TryGetRgb(ReadOnlySpan<float> color, out Vector3 rgb)
    {
        if (_transform is null)
        {
            rgb = _alternate is null ? new Vector3(color) : default;
            return _alternate is null || _alternate.TryGetRgb(color, out rgb);
        }

        Span<byte> levels = stackalloc byte[Components];
        for (int i = 0; i < levels.Length; i++)
        {
            float level = color[i] * 255;
            levels[i] =
                level >= 255 ? (byte)255
                : level > 0 ? (byte)level
                : (byte)0;
        }

        Span<byte> found = stackalloc byte[3];
        _transform.Transform(levels, found, 1);
        rgb = new Vector3(found[0], found[1], found[2]) / 255;
        return true;
    }

    internal override void Convert(ReadOnlySpan<byte> samples, Span<byte> rgb)
    {
        if (_transform is not null)
            _transform.Transform(samples, rgb, rgb.Length / 3);
        else if (_alternate is not null)
            _alternate.Convert(samples, rgb);
        else
            samples[..rgb.Length].CopyTo(rgb);
    }

    // The profile that most files carry, which its length and name tell.
    private static bool IsSrgbProfile(ReadOnlySpan<byte> profile) =>
        profile.Length == 3144 && profile[400..].StartsWith("sRGB IEC61966-2.1"u8);

    private static ColorTransform? CreateTransform(
        ReadOnlyMemory<byte> bytes,
        int components,
        CancellationToken cancellationToken
    )
    {
        try
        {
            ColorProfile profile = ColorProfile.Parse(bytes, null, cancellationToken);
            (ColorSpaceClass space, PixelFormat format) = components switch
            {
                1 => (ColorSpaceClass.Gray, PixelFormat.Gray8),
                3 => (ColorSpaceClass.Rgb, PixelFormat.Rgb8),
                _ => (ColorSpaceClass.Cmyk, PixelFormat.Cmyk8),
            };
            if (profile.ColorSpace != space || !profile.CanBeSource(RenderingIntent.Perceptual))
                return null;
            var options = new ColorConversionOptions { Intent = RenderingIntent.Perceptual, BlackPointCompensation = false };
            return ColorTransform.Create(profile, format, ColorProfile.SRgb, PixelFormat.Rgb8, options);
        }
        catch (FileFormatException)
        {
            return null;
        }
    }
}
