namespace Darkraise.Win32UI.Automation.Elements;

/// <summary>
/// The canonical MSAA role names: the English text <c>GetRoleText</c> gives for each <see cref="ElementRole"/>, the
/// same whatever the system's display language.
/// </summary>
public static class ElementRoleNames
{
    static readonly string[] s_names =
    [
        "title bar",
        "menu bar",
        "scroll bar",
        "grip",
        "sound",
        "cursor",
        "caret",
        "alert",
        "window",
        "client",
        "popup menu",
        "menu item",
        "tool tip",
        "application",
        "document",
        "pane",
        "chart",
        "dialog",
        "border",
        "grouping",
        "separator",
        "tool bar",
        "status bar",
        "table",
        "column header",
        "row header",
        "column",
        "row",
        "cell",
        "link",
        "help balloon",
        "character",
        "list",
        "list item",
        "outline",
        "outline item",
        "page tab",
        "property page",
        "indicator",
        "graphic",
        "text",
        "editable text",
        "push button",
        "check box",
        "radio button",
        "combo box",
        "drop down",
        "progress bar",
        "dial",
        "hot key field",
        "slider",
        "spin box",
        "diagram",
        "animation",
        "equation",
        "drop down button",
        "menu button",
        "grid drop down button",
        "white space",
        "page tab list",
        "clock",
        "split button",
        "IP address",
        "outline button",
    ];

    static readonly Dictionary<string, ElementRole> s_roles = Index();

    /// <summary>Every name, in <see cref="ElementRole"/> order from <see cref="ElementRole.TitleBar"/>.</summary>
    public static IReadOnlyList<string> All { get; } = Array.AsReadOnly(s_names);

    /// <summary>The canonical name of <paramref name="role"/>, or null for <see cref="ElementRole.None"/> or an unlisted value.</summary>
    public static string? Name(ElementRole role)
    {
        var index = (int)role - 1;
        return index >= 0 && index < s_names.Length ? s_names[index] : null;
    }

    /// <summary>The role a canonical name stands for. The comparison is ordinal and case-sensitive.</summary>
    public static bool TryParse(string name, out ElementRole role)
    {
        ArgumentNullException.ThrowIfNull(name);
        return s_roles.TryGetValue(name, out role);
    }

    static Dictionary<string, ElementRole> Index()
    {
        var roles = new Dictionary<string, ElementRole>(s_names.Length, StringComparer.Ordinal);
        for (var i = 0; i < s_names.Length; i++)
            roles.Add(s_names[i], (ElementRole)(i + 1));
        return roles;
    }
}
