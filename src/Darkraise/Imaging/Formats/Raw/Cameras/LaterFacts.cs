using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Raw.Cameras;

/// <summary>Places in Canon's colour data, counted in shorts; 0 for what a layout has not.</summary>
/// <param name="Gains">The as-shot gains of red, green, green and blue.</param>
/// <param name="Black">The black of the same four.</param>
/// <param name="OtherBlack">Where they are when <paramref name="Black"/> holds zeros.</param>
/// <param name="SmallRaw">The gains of a small raw's four.</param>
internal readonly record struct CanonColorLayout(int Gains, int Black = 0, int OtherBlack = 0, int SmallRaw = 0);

/// <summary>
/// The numbers of single cameras whose only source is LibRaw. They are in Formats/Raw/LibRaw, as the bodies of the partial
/// methods here; without that folder every member answers that it knows nothing, and the callers take dcraw's rule.
/// </summary>
internal static partial class LaterFacts
{
    /// <summary>The lit part of a stored picture that is known by its camera and size, or null.</summary>
    /// <param name="make">The maker's name as <see cref="VendorTiff.Make"/> gives it.</param>
    /// <param name="model">The model without the maker's name.</param>
    /// <param name="width">The stored columns.</param>
    /// <param name="height">The stored rows.</param>
    /// <returns>A part that starts at an even column and row and may reach past the picture.</returns>
    public static RectI? LitPart(string make, string model, int width, int height)
    {
        RectI? part = null;
        LitPartCore(make, model, width, height, ref part);
        return part;
    }

    /// <summary>The margins of a Canon sensor by its size: a row of <see cref="Canon.CanonMargins"/>'s table, or null.</summary>
    public static ushort[]? CanonSensor(int width, int height)
    {
        ushort[]? row = null;
        CanonSensorCore(width, height, ref row);
        return row;
    }

    /// <summary>The layout of Canon's colour data by the count of the entry and the version in its first number, or null.</summary>
    public static CanonColorLayout? CanonColors(int count, int version)
    {
        CanonColorLayout? layout = null;
        CanonColorsCore(count, version, ref layout);
        return layout;
    }

    /// <summary>The gains of a RAF's own directory as the camera means them; <paramref name="stated"/> itself when it does.</summary>
    /// <param name="model">The model without the maker's name.</param>
    /// <param name="stated">Red, green and blue as the file has them.</param>
    public static double[] FujifilmGains(string model, double[] stated)
    {
        FujifilmGainsCore(model, ref stated);
        return stated;
    }

    /// <summary>
    /// The entries of Kodak's directory with the left, top, width and height of the part an EasyShare camera shows, or empty.
    /// </summary>
    public static ReadOnlySpan<ushort> KodakCrop()
    {
        ReadOnlySpan<ushort> tags = default;
        KodakCropCore(ref tags);
        return tags;
    }

    /// <summary>The gains of red, green and blue from a Kodak sensor's answers to a grey, rounded as the camera's, or null.</summary>
    public static double[]? KodakGains(double red, double green, double blue)
    {
        double[]? gains = null;
        KodakGainsCore(red, green, blue, ref gains);
        return gains;
    }

    /// <summary>
    /// The white level of a Nikon that stores 12 bits in the high ones of a word and counts its levels in the whole word; 0 for
    /// one that counts them in 12 bits.
    /// </summary>
    /// <param name="model">The model without the maker's name.</param>
    public static int NikonWordWhite(string model)
    {
        int white = 0;
        NikonWordWhiteCore(model, ref white);
        return white;
    }

    /// <summary>Whether a Phase One form's black tables by row and column count beside its black level.</summary>
    public static bool HasPhaseOneBlackTables(int format)
    {
        bool has = true;
        PhaseOneBlackTablesCore(format, ref has);
        return has;
    }

    static partial void LitPartCore(string make, string model, int width, int height, ref RectI? part);

    static partial void CanonSensorCore(int width, int height, ref ushort[]? row);

    static partial void CanonColorsCore(int count, int version, ref CanonColorLayout? layout);

    static partial void FujifilmGainsCore(string model, ref double[] gains);

    static partial void KodakCropCore(ref ReadOnlySpan<ushort> tags);

    static partial void KodakGainsCore(double red, double green, double blue, ref double[]? gains);

    static partial void NikonWordWhiteCore(string model, ref int white);

    static partial void PhaseOneBlackTablesCore(int format, ref bool has);
}
