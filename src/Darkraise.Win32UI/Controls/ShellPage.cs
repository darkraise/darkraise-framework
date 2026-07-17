namespace Darkraise.Win32UI.Controls;

using Darkraise.Mvvm;

/// <summary>
/// A page declaration for <see cref="AppShell"/> / <see cref="Mvvm.AppShellViewModel"/>. Built only via
/// <see cref="ForControl"/> / <see cref="ForScreen"/> so exactly one content source is set. The content
/// factory is invoked lazily on first navigation.
/// </summary>
public sealed class ShellPage
{
    private ShellPage(string key, string label, IconKind icon, string? category)
    {
        Key = key ?? throw new ArgumentNullException(nameof(key));
        Label = label ?? throw new ArgumentNullException(nameof(label));
        Icon = icon;
        Category = category;
    }

    public string Key { get; }
    public string Label { get; }
    public IconKind Icon { get; }
    public string? Category { get; }

    /// <summary>
    /// Optional count/status text rendered as a small trailing <see cref="Controls.Badge"/> on the
    /// page's <see cref="SidebarItem"/> (e.g. an unread or running-jobs count). Null means no badge.
    /// </summary>
    public string? Badge { get; private init; }

    internal Func<Control>? ControlFactory { get; private init; }
    internal Func<DarkraiseScreen>? ScreenFactory { get; private init; }

    /// <summary>A page whose content is a plain Control (wrapped in a ShellContentPage screen).</summary>
    public static ShellPage ForControl(
        string key,
        string label,
        IconKind icon,
        Func<Control> content,
        string? category = null,
        string? badge = null
    )
    {
        ArgumentNullException.ThrowIfNull(content);
        return new ShellPage(key, label, icon, category) { ControlFactory = content, Badge = badge };
    }

    /// <summary>A page whose content is a screen ViewModel (resolved to its view via DataTemplateBinder).</summary>
    public static ShellPage ForScreen(
        string key,
        string label,
        IconKind icon,
        Func<DarkraiseScreen> content,
        string? category = null,
        string? badge = null
    )
    {
        ArgumentNullException.ThrowIfNull(content);
        return new ShellPage(key, label, icon, category) { ScreenFactory = content, Badge = badge };
    }
}
