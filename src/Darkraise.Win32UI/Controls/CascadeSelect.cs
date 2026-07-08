namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout;

/// <summary>
/// Multi-level dependent dropdowns — mirrors the web template's
/// <c>&lt;CascadeSelect&gt;</c>. Renders N <see cref="ComboBox"/>es in
/// a horizontal row; selecting a value in one populates the next from
/// the registered <see cref="Levels"/> callback.
/// </summary>
public class CascadeSelect : Panel
{
    public CascadeSelect()
    {
        Padding = new Padding(0);
        Layout = new StackLayout(Orientation.Horizontal, 8) { Align = StackAlign.Center };
    }

    /// <summary>
    /// Set the level data. Each level is a function: given the cumulative
    /// path of previous selections, returns the options for this level.
    /// </summary>
    public void SetLevels(params System.Func<string[], string[]>[] levels)
    {
        while (Children.Count > 0)
            Remove(Children[0]);
        var path = new System.Collections.Generic.List<string>();
        for (int li = 0; li < levels.Length; li++)
        {
            var cbx = new ComboBox { Placeholder = "Select…" };
            cbx.Items.AddRange(levels[li](path.ToArray()));
            int capturedLevel = li;
            var capturedLevels = levels;
            cbx.SelectionChanged += idx =>
            {
                // Clearing downstream combos re-fires their SelectionChanged with idx=-1 after
                // the path was already truncated, so the path may be shorter than this level.
                if (path.Count > capturedLevel)
                    path.RemoveRange(capturedLevel, path.Count - capturedLevel);
                if (idx >= 0)
                    path.Add(cbx.Items[idx]);
                // Repopulate downstream levels.
                for (int j = capturedLevel + 1; j < Children.Count; j++)
                {
                    if (Children[j] is ComboBox next)
                    {
                        next.Items.Clear();
                        next.Items.AddRange(capturedLevels[j](path.ToArray()));
                        next.SelectedIndex = -1;
                    }
                }
            };
            Add(cbx);
        }
    }
}
