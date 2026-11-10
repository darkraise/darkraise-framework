namespace Darkraise.Win32UI.Text;

/// <summary>Shortens a file name to a width by cutting it in the middle, keeping its extension and the end of its
/// stem so names that differ only there stay distinct.</summary>
public static class NameFit
{
    /// <summary><paramref name="name"/> whole when it fits <paramref name="room"/>, else cut in its middle with an
    /// ellipsis, keeping the extension and the end of the stem. When no middle cut fits, the name is cut at its end,
    /// down to "…" alone. Widths come from <paramref name="measure"/>.</summary>
    public static string CutMiddle(string name, float room, Func<string, float> measure)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(measure);
        if (measure(name) <= room)
            return name;
        float ell = measure("…");
        int dot = name.LastIndexOf('.');
        string extension = dot > 0 ? name[dot..] : "";
        string tail = "";
        for (int keep = name.Length - 1; keep >= 1; keep--)
        {
            if (measure(name[^keep..]) <= (room - ell) / 2)
            {
                tail = name[^keep..];
                break;
            }
        }
        if (extension.Length > tail.Length && measure(extension) <= room - ell)
            tail = extension;
        if (tail.Length == 0)
            return CutEnd(name, room, measure);
        float headRoom = room - ell - measure(tail);
        for (int keep = name.Length - tail.Length; keep >= 1; keep--)
        {
            string head = name[..keep];
            if (measure(head) <= headRoom)
                return head + "…" + tail;
        }
        return CutEnd("…" + tail, room, measure);
    }

    private static string CutEnd(string text, float room, Func<string, float> measure)
    {
        if (measure(text) <= room)
            return text;
        for (int keep = text.Length - 1; keep > 0; keep--)
        {
            string cut = text[..keep].TrimEnd() + "…";
            if (measure(cut) <= room)
                return cut;
        }
        return "…";
    }
}
