namespace Darkraise.Win32UI.Mvvm;

using Darkraise.Logging;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;

/// <summary>
/// Base for an application shell ViewModel. Subclass, mark the SUBCLASS [RootViewModel], and declare
/// pages in the constructor. The framework <see cref="AppShellView"/> builds the shell UI; the app
/// writes no view code. Navigation flows through the bound AppShell (set via <see cref="Navigator"/>).
/// </summary>
public abstract class AppShellViewModel : OneActiveConductor<DarkraiseScreen>
{
    private readonly List<ShellPage> _pages = [];
    public IReadOnlyList<ShellPage> Pages => _pages;

    /// <summary>Set by <see cref="AppShellView"/> to the bound AppShell's NavigateAsync.</summary>
    internal Func<string, Task>? Navigator { get; set; }

    internal ISimpleLogger? ShellLogger => Logger;

    protected void AddPage(ShellPage page) => _pages.Add(page ?? throw new ArgumentNullException(nameof(page)));

    protected void AddControlPage(string key, string label, IconKind icon, Func<Control> content, string? category = null) =>
        AddPage(ShellPage.ForControl(key, label, icon, content, category));

    protected void AddScreenPage(
        string key,
        string label,
        IconKind icon,
        Func<DarkraiseScreen> content,
        string? category = null
    ) => AddPage(ShellPage.ForScreen(key, label, icon, content, category));

    protected void AddScreenPage<TScreen>(string key, string label, IconKind icon, string? category = null)
        where TScreen : DarkraiseScreen => AddPage(ShellPage.ForScreen(key, label, icon, () => Resolve<TScreen>(), category));

    public Task NavigateAsync(string key) => Navigator?.Invoke(key) ?? Task.CompletedTask;
}
