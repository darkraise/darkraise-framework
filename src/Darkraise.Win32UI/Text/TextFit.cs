namespace Darkraise.Win32UI.Text;

/// <summary>Shortens a label to a width by cutting it at its end, never below a floor of characters, so a short label
/// stays readable even when it overflows its room.</summary>
public static class TextFit
{
    /// <summary><paramref name="text"/> whole when it fits <paramref name="room"/> or is no longer than
    /// <paramref name="keep"/> characters; else the longest prefix of at least <paramref name="keep"/> characters,
    /// trailing whitespace trimmed, plus "…" that fits; else the <paramref name="keep"/>-character prefix plus "…". A
    /// cut never splits a surrogate pair. Widths come from <paramref name="measure"/>.</summary>
    public static string CutEnd(string text, float room, Func<string, float> measure, int keep)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(measure);
        ArgumentOutOfRangeException.ThrowIfNegative(keep);
        if (text.Length <= keep || measure(text) <= room)
            return text;
        for (int length = text.Length - 1; length > keep; length--)
        {
            if (char.IsHighSurrogate(text[length - 1]))
                continue;
            string prefix = text[..length].TrimEnd();
            if (prefix.Length < keep)
                continue;
            string cut = prefix + "…";
            if (measure(cut) <= room)
                return cut;
        }
        int floor = keep > 0 && char.IsHighSurrogate(text[keep - 1]) ? keep + 1 : keep;
        return text[..floor] + "…";
    }
}
