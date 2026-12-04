namespace Darkraise.Win32UI.Mvvm;

using Darkraise.Logging;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;

/// <summary>How <see cref="AppShellView"/> composes the title-bar caption.</summary>
public enum ShellTitleMode
{
    /// <summary>"{App name} — {Current page}" (app name from <see cref="Darkraise.Mvvm.IScreen.DisplayName"/>).</summary>
    AppAndPage,

    /// <summary>"{App name}" only — the current page already appears as the page's content heading.</summary>
    AppOnly,
}

/// <summary>
/// Base for an application shell ViewModel. Subclass, mark the SUBCLASS [RootViewModel], and declare
/// pages in the constructor. The framework <see cref="AppShellView"/> builds the shell UI; the app
/// writes no view code. Navigation flows through the bound AppShell (set via <see cref="Navigator"/>).
/// </summary>
public abstract class AppShellViewModel : OneActiveConductor<DarkraiseScreen>
{
    private readonly List<ShellPage> _pages = [];
    public IReadOnlyList<ShellPage> Pages => _pages;

    /// <summary>
    /// Title-bar caption format. The app name is this shell's <see cref="Darkraise.Mvvm.IScreen.DisplayName"/>,
    /// which the bootstrapper defaults from <c>ApplicationConfiguration.ApplicationName</c>.
    /// </summary>
    public ShellTitleMode TitleMode { get; set; } = ShellTitleMode.AppAndPage;

    /// <summary>
    /// Optional custom title-bar brand icon — any control: a themed <see cref="Icon"/> with a different
    /// <see cref="IconKind"/>, or an <see cref="ImageView"/> showing a logo file (load it with
    /// <see cref="ImageView.LoadFile"/>; PNG/JPEG/BMP/GIF/TIFF/ICO). Give it an explicit size to fit the
    /// title bar. When null, the shell renders its default sparkles icon.
    /// </summary>
    public Control? TitleIcon { get; set; }

    /// <summary>Optional control hosted in the title bar's trailing area, to the LEFT of the built-in theme
    /// switcher (which remains). Any control — a button, a <see cref="Darkraise.Win32UI.Controls.Swap"/> toggle,
    /// a status label. When null, only the theme switcher shows.</summary>
    public Control? TitleBarTrailing { get; set; }

    /// <summary>Optional panel docked to the right edge, persisting across page navigation. Use a
    /// <see cref="Darkraise.Win32UI.Controls.DockPane"/> for the slide/resize behaviour, or any control.</summary>
    public Control? RightPanel { get; set; }

    /// <summary>Optional application bar hosted across the top of the content region (above the navigation
    /// host, right of the sidebar), persisting across page navigation. Typically an
    /// <see cref="Darkraise.Win32UI.Controls.AppBar"/>, but any control works.</summary>
    public Control? AppBar { get; set; }

    /// <summary>Optional panel docked to the bottom edge, persisting across page navigation.</summary>
    public Control? BottomPanel { get; set; }

    /// <summary>Optional strip docked across the very bottom of the content region — typically a
    /// <see cref="Darkraise.Win32UI.Controls.StatusBar"/>. Sits below <see cref="BottomPanel"/>.</summary>
    public Control? StatusBar { get; set; }

    /// <summary>Optional control hosted in the sidebar's footer slot (below the nav sections) —
    /// typically an identity or status card. Forwarded to <see cref="Sidebar.Footer"/>.</summary>
    public Control? SidebarFooter { get; set; }

    /// <summary>Set by <see cref="AppShellView"/> to the bound AppShell's NavigateAsync.</summary>
    internal Func<string, Task>? Navigator { get; set; }

    internal ISimpleLogger? ShellLogger => Logger;

    protected void AddPage(ShellPage page) => _pages.Add(page ?? throw new ArgumentNullException(nameof(page)));

    protected void AddControlPage(
        string key,
        string label,
        IconKind icon,
        Func<Control> content,
        string? category = null,
        string? badge = null
    ) => AddPage(ShellPage.ForControl(key, label, icon, content, category, badge));

    protected void AddScreenPage(
        string key,
        string label,
        IconKind icon,
        Func<DarkraiseScreen> content,
        string? category = null,
        string? badge = null
    ) => AddPage(ShellPage.ForScreen(key, label, icon, content, category, badge));

    protected void AddScreenPage<TScreen>(string key, string label, IconKind icon, string? category = null, string? badge = null)
        where TScreen : DarkraiseScreen =>
        AddPage(ShellPage.ForScreen(key, label, icon, () => Resolve<TScreen>(), category, badge));

    public Task NavigateAsync(string key) => Navigator?.Invoke(key) ?? Task.CompletedTask;

    /// <summary>
    /// Asked by the bound <see cref="AppShell"/> before it leaves the current page, for a sidebar click and for
    /// <see cref="NavigateAsync"/> alike. Return false to stay, for example after the page asked whether to
    /// drop unsaved work and the user kept it. <paramref name="fromKey"/> is null before the first page opens.
    /// </summary>
    public virtual Task<bool> CanNavigateAsync(string? fromKey, string toKey) => Task.FromResult(true);
}
