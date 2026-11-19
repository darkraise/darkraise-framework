namespace Darkraise.Win32UI.Text;

/// <summary>Shortens a label to a width by cutting it at its end, never below a floor of characters, so a short label
/// stays readable even when it overflows its room.</summary>
public static class TextFit
{
    /// <summary><paramref name="text"/> whole when it fits <paramref name="room"/> or is no longer than
    /// <paramref name="keep"/> characters; else the longest prefix of at least <paramref name="keep"/> characters plus
    /// "…" that fits; else the <paramref name="keep"/>-character prefix plus "…". Widths come from
    /// <paramref name="measure"/>.</summary>
    public static string CutEnd(string text, float room, Func<string, float> measure, int keep)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(measure);
        ArgumentOutOfRangeException.ThrowIfNegative(keep);
        if (text.Length <= keep || measure(text) <= room)
            return text;
        for (int length = text.Length - 1; length > keep; length--)
        {
            string cut = text[..length].TrimEnd() + "…";
            if (measure(cut) <= room)
                return cut;
        }
        return text[..keep] + "…";
    }
}
