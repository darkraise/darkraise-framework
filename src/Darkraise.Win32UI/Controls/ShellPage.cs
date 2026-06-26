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

    internal Func<Control>? ControlFactory { get; private init; }
    internal Func<DarkraiseScreen>? ScreenFactory { get; private init; }

    /// <summary>A page whose content is a plain Control (wrapped in a ShellContentPage screen).</summary>
    public static ShellPage ForControl(string key, string label, IconKind icon, Func<Control> content, string? category = null)
    {
        ArgumentNullException.ThrowIfNull(content);
        return new ShellPage(key, label, icon, category) { ControlFactory = content };
    }

    /// <summary>A page whose content is a screen ViewModel (resolved to its view via DataTemplateBinder).</summary>
    public static ShellPage ForScreen(
        string key,
        string label,
        IconKind icon,
        Func<DarkraiseScreen> content,
        string? category = null
    )
    {
        ArgumentNullException.ThrowIfNull(content);
        return new ShellPage(key, label, icon, category) { ScreenFactory = content };
    }
}
