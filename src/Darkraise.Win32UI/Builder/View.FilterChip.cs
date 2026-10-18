namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

public static partial class View
{
    /// <summary>Creates a filter chip in the given mode.</summary>
    public static Controls.FilterChip FilterChip(
        string text,
        FilterChipMode mode = FilterChipMode.Filter,
        bool selected = false
    ) =>
        new()
        {
            Text = text,
            Mode = mode,
            IsSelected = selected,
        };

    /// <summary>Creates a wrapping bar of filter chips; single selection makes it a radio group.</summary>
    public static Controls.FilterChipGroup FilterChipGroup(bool singleSelection, params Controls.FilterChip[] chips)
    {
        var group = new Controls.FilterChipGroup { SingleSelection = singleSelection };
        foreach (var chip in chips)
            group.AddChip(chip);
        return group;
    }
}
