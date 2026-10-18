namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

public static partial class View
{
    /// <summary>Creates a command palette over the given sources; open it with <see cref="Controls.CommandPalette.Open"/>.</summary>
    public static Controls.CommandPalette CommandPalette(params ICommandPaletteSource[] sources)
    {
        var palette = new Controls.CommandPalette();
        foreach (var source in sources)
            palette.Sources.Add(source);
        return palette;
    }
}
