namespace Darkraise.Imaging.Editor.Input;

using System.Text;

/// <summary>
/// A <see cref="CommandId"/> as a person would read it: <c>ToolBrush</c> becomes "Tool Brush".
///
/// <para>
/// Derived rather than tabulated. A hand-written table of sixty display names would rot the first time a
/// command was renamed, and the rot would be invisible — the table would simply keep showing the old
/// name. Shared by the Preferences ▸ Shortcuts page and the cheat sheet because two copies of this would
/// eventually disagree about what a command is called, on two surfaces a person compares side by side.
/// </para>
/// </summary>
public static class CommandLabel
{
    public static string For(CommandId command)
    {
        string name = command.ToString();
        var text = new StringBuilder(name.Length + 8);
        for (int i = 0; i < name.Length; i++)
        {
            // A boundary is a capital that follows a lower-case letter, so runs of capitals stay
            // together: "ShowAbout" reads as "Show About" and an id like "ToolSpotHeal" does not
            // become "Tool Spot Heal " with a stray break inside an acronym.
            if (i > 0 && char.IsUpper(name[i]) && !char.IsUpper(name[i - 1]))
                text.Append(' ');
            text.Append(name[i]);
        }
        return text.ToString();
    }
}
