using System.Runtime.CompilerServices;

namespace Darkraise.Media;

/// <summary>
/// What the colours of a video mean, as the numbers of ITU-T H.273 tell it, which all containers and codecs use; 2 stands for what is
/// not known.
/// </summary>
/// <param name="Primaries">What red, green and blue are: 1 for BT.709, 9 for BT.2020.</param>
/// <param name="Transfer">The curve from samples to light: 1 for BT.709, 16 for PQ and 18 for HLG, which are those of HDR.</param>
/// <param name="Matrix">How brightness and colours are mixed from red, green and blue: 1 for BT.709, 6 for BT.601, 9 for BT.2020.</param>
/// <param name="IsFullRange">Whether samples use all values, and not only those from 16 to 235 of 255.</param>
/// <exception cref="ArgumentOutOfRangeException">A number is not from 0 to 255.</exception>
public sealed record MediaColor(int Primaries, int Transfer, int Matrix, bool IsFullRange)
{
    private const int Untold = 2;

    /// <summary>What red, green and blue are.</summary>
    public int Primaries
    {
        get;
        init => field = Check(value);
    } = Check(Primaries);

    /// <summary>The curve from samples to light.</summary>
    public int Transfer
    {
        get;
        init => field = Check(value);
    } = Check(Transfer);

    /// <summary>How brightness and colours are mixed from red, green and blue.</summary>
    public int Matrix
    {
        get;
        init => field = Check(value);
    } = Check(Matrix);

    /// <summary>What a file says, where numbers that cannot be count as not known; null when that is all of them.</summary>
    internal static MediaColor? Of(long primaries, long transfer, long matrix, bool isFullRange)
    {
        var color = new MediaColor(Known(primaries), Known(transfer), Known(matrix), isFullRange);
        return color is { Primaries: Untold, Transfer: Untold, Matrix: Untold, IsFullRange: false } ? null : color;

        static int Known(long number) => number is >= 0 and <= byte.MaxValue ? (int)number : Untold;
    }

    private static int Check(int number, [CallerArgumentExpression(nameof(number))] string? name = null) =>
        number is >= 0 and <= byte.MaxValue
            ? number
            : throw new ArgumentOutOfRangeException(name, number, "What colours mean is told by numbers from 0 to 255.");
}
