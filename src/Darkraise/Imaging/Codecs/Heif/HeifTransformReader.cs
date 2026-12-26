// Origin: https://github.com/AOMediaCodec/libavif/blob/v1.4.2/src/avif.c, src/utils.c, src/exif.c
// Version: libavif 1.4.2, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Primitives;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Codecs.Heif;

// An image item's transformative properties as one HeifTransforms: the clean aperture as libavif's
// avifCropRectFromCleanApertureBox computes it (its int32 fraction arithmetic and its refusals), and irot and imir as
// the EXIF orientation avifImageIrotImirToExifOrientation gives (imir axis 0 exchanges top and bottom, HEIF 2022).
internal static class HeifTransformReader
{
    // MIAF's order of the transformative properties; an item associates them in this order, each at most once.
    private static readonly string[] Order = ["clap", "irot", "imir"];

    public static bool HasTransforms(IReadOnlyList<HeifPropertyAssociation> properties) =>
        properties.Any(p => p.Property is HeifClap or HeifIrot or HeifImir);

    public static HeifTransforms Read(uint itemId, IReadOnlyList<HeifPropertyAssociation> properties, SizeI size)
    {
        HeifClap? clap = null;
        HeifIrot? irot = null;
        HeifImir? imir = null;
        int last = -1;
        var seen = new List<string>();
        foreach (HeifPropertyAssociation association in properties)
        {
            int rank;
            switch (association.Property)
            {
                case HeifClap c:
                    clap = c;
                    rank = 0;
                    break;
                case HeifIrot r:
                    irot = r;
                    rank = 1;
                    break;
                case HeifImir m:
                    imir = m;
                    rank = 2;
                    break;
                default:
                    continue;
            }

            seen.Add(Order[rank]);
            if (rank <= last)
            {
                throw new UnsupportedFormatException(
                    $"item {itemId} associates its transformative properties as [{string.Join(", ", seen)}], not once each in MIAF's order clap, irot, imir."
                );
            }

            last = rank;
        }

        RectI? crop = clap is null ? null : CleanAperture(itemId, clap, size);
        return new HeifTransforms(crop, Orientation(irot?.Angle / 90, imir?.Axis));
    }

    // avifCropRectFromCleanApertureBox: a crop that is not whole pixels, or leaves the image, is refused.
    public static RectI CleanAperture(uint itemId, HeifClap clap, SizeI size)
    {
        int widthN = (int)clap.WidthN;
        int widthD = (int)clap.WidthD;
        int heightN = (int)clap.HeightN;
        int heightD = (int)clap.HeightD;
        int horizOffD = (int)clap.HorizOffD;
        int vertOffD = (int)clap.VertOffD;
        string? refusal = null;
        if (widthD <= 0 || heightD <= 0 || horizOffD <= 0 || vertOffD <= 0)
        {
            refusal = "a denominator that is not strictly positive";
        }
        else if (widthN < 0 || heightN < 0)
        {
            refusal = "a negative width or height";
        }
        else if (widthN % widthD != 0 || heightN % heightD != 0)
        {
            refusal = "a width or height that is not an integer";
        }

        if (refusal is null)
        {
            int clapW = widthN / widthD;
            int clapH = heightN / heightD;
            if (
                Add(Center(size.Width), new Fraction(clap.HorizOffN, horizOffD), out Fraction centerX)
                && Add(Center(size.Height), new Fraction(clap.VertOffN, vertOffD), out Fraction centerY)
                && Subtract(centerX, new Fraction(clapW, 2), out Fraction cropX)
                && Subtract(centerY, new Fraction(clapH, 2), out Fraction cropY)
            )
            {
                if (cropX.N % cropX.D != 0 || cropY.N % cropY.D != 0)
                {
                    refusal = "a crop offset that is not an integer";
                }
                else if (cropX.N < 0 || cropY.N < 0)
                {
                    refusal = "a negative crop offset";
                }
                else
                {
                    long x = cropX.N / cropX.D;
                    long y = cropY.N / cropY.D;
                    if (clapW == 0 || clapH == 0 || x + clapW > size.Width || y + clapH > size.Height)
                    {
                        refusal = "a crop outside the image";
                    }
                    else
                    {
                        return new RectI((int)x, (int)y, clapW, clapH);
                    }
                }
            }
            else
            {
                refusal = "a crop that overflows 32 bits";
            }
        }

        throw new MalformedFileException(
            $"item {itemId} has a clap box with {refusal} for its {size.Width}x{size.Height} image."
        );
    }

    // avifImageIrotImirToExifOrientation; angle in quarter turns anticlockwise, null for an absent property.
    public static int Orientation(int? angle, int? axis) =>
        (angle ?? 0) switch
        {
            0 => axis switch
            {
                null => 1,
                0 => 4,
                _ => 2,
            },
            1 => axis switch
            {
                null => 8,
                0 => 5,
                _ => 7,
            },
            2 => axis switch
            {
                null => 3,
                0 => 2,
                _ => 4,
            },
            _ => axis switch
            {
                null => 6,
                0 => 7,
                _ => 5,
            },
        };

    private readonly record struct Fraction(long N, long D);

    private static Fraction Center(int dimension) => dimension % 2 != 0 ? new(dimension, 2) : new(dimension >> 1, 1);

    private static bool Overflows(long value) => value is < int.MinValue or > int.MaxValue;

    private static Fraction Simplify(Fraction f)
    {
        long a = Math.Abs(f.N);
        long b = Math.Abs(f.D);
        while (b != 0)
        {
            (a, b) = (b, a % b);
        }

        return a > 1 ? new Fraction(f.N / a, f.D / a) : f;
    }

    private static bool CommonDenominator(ref Fraction a, ref Fraction b)
    {
        a = Simplify(a);
        b = Simplify(b);
        if (a.D == b.D)
        {
            return true;
        }

        var an = new Fraction(a.N * b.D, a.D * b.D);
        var bn = new Fraction(b.N * a.D, b.D * a.D);
        if (Overflows(an.N) || Overflows(an.D) || Overflows(bn.N) || Overflows(bn.D))
        {
            return false;
        }

        (a, b) = (an, bn);
        return true;
    }

    private static bool Add(Fraction a, Fraction b, out Fraction result) => Combine(a, b, 1, out result);

    private static bool Subtract(Fraction a, Fraction b, out Fraction result) => Combine(a, b, -1, out result);

    private static bool Combine(Fraction a, Fraction b, int sign, out Fraction result)
    {
        result = default;
        if (!CommonDenominator(ref a, ref b))
        {
            return false;
        }

        long n = a.N + (sign * b.N);
        if (Overflows(n))
        {
            return false;
        }

        result = Simplify(new Fraction(n, a.D));
        return true;
    }
}
