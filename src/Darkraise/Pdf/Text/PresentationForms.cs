using System.Collections.Frozen;

namespace Darkraise.Pdf.Text;

/// <summary>Letters that fonts have in forms of their own, which texts are not searched for.</summary>
internal static partial class PresentationForms
{
    private const int FirstLigature = 0xFB00;
    private const int LastLigature = 0xFB06;

    private static readonly FrozenDictionary<char, string> Letters = Entries
        .Split('|')
        .ToFrozenDictionary(entry => entry[0], entry => entry[1..]);

    /// <summary>The letters a character stands for; null when it stands for itself.</summary>
    /// <param name="value">The character.</param>
    /// <param name="runsToLeft">Whether it is in a run to the left; else only the Latin ligatures are taken apart.</param>
    internal static string? Find(int value, bool runsToLeft) =>
        value <= char.MaxValue && (runsToLeft || value is >= FirstLigature and <= LastLigature)
            ? Letters.GetValueOrDefault((char)value)
            : null;
}
