using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Tests.Automation.Windows;

namespace Darkraise.Win32UI.Tests.Automation.Providers;

[Collection(AutomationWindowsCollectionDefinition.Name)]
public sealed class NavigationFragmentTests : IDisposable
{
    const int ButtonControlType = 50000;
    const int ListItemControlType = 50007;
    const int ListControlType = 50008;
    static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    readonly UiaTestClient _client = new();
    UiaTestWindow? _window;

    public NavigationFragmentTests() => DataTemplateBinder.Register<ShellContentPage, ShellContentPageView>();

    public void Dispose()
    {
        _window?.Dispose();
        _client.Dispose();
    }

    sealed class Conductor : OneActiveConductor<DarkraiseScreen>;

    [Fact]
    public void PaginationButtons_Invoke()
    {
        Pagination pagination = null!;
        _window = new UiaTestWindow(
            "Pagination probe",
            window =>
            {
                pagination = new Pagination
                {
                    AutomationId = "pages",
                    TotalPages = 10,
                    Width = 460,
                    Height = 44,
                };
                window.Add(pagination);
            }
        );
        var owner = _client.FindByAutomationId(_client.ElementFromHandle(_window.Handle), "pages")!;

        var buttons = _client.Children(owner);
        var names = buttons.Select(button => button.CurrentName).ToList();

        Assert.Equal("Previous", names[0]);
        Assert.Equal("1", names[1]);
        Assert.Equal("Next", names[^1]);
        Assert.Contains("10", names);
        Assert.All(buttons, button => Assert.Equal(ButtonControlType, button.CurrentControlType));
        Assert.All(buttons, button => Assert.True(button.Supports(UiaIds.InvokePattern)));
        var next = buttons[^1];

        next.Invoke();

        Assert.True(SpinWait.SpinUntil(() => _window.Run(() => pagination.CurrentPage) == 2, Wait));
        // The Next button keeps its identity across the page change, so the same element moves on again.
        next.Invoke();
        Assert.True(SpinWait.SpinUntil(() => _window.Run(() => pagination.CurrentPage) == 3, Wait));
    }

    [Fact]
    public void AppShellNav_SelectsPage()
    {
        AppShell shell = null!;
        _window = new UiaTestWindow(
            "Shell probe",
            window =>
            {
                shell = new AppShell { Width = 640, Height = 400 };
                shell.Bind(
                    new Conductor(),
                    [
                        ShellPage.ForControl("home", "Home", IconKind.House, () => new Panel()),
                        ShellPage.ForControl("library", "Library", IconKind.Info, () => new Panel(), "Library"),
                    ]
                );
                window.Add(shell);
            }
        );
        var root = _client.ElementFromHandle(_window.Handle);
        var list = _client.FindByAutomationId(root, "nav.section.library")!;

        var items = _client.Children(list);

        Assert.Equal("Library", list.CurrentName);
        Assert.Equal("Navigation", _client.FindByAutomationId(root, "nav.section.main")!.CurrentName);
        Assert.Equal("nav.home", _client.Children(_client.FindByAutomationId(root, "nav.section.main")!)[0].CurrentAutomationId);
        Assert.Equal(["Library"], items.Select(item => item.CurrentName));
        Assert.Equal(["nav.library"], items.Select(item => item.CurrentAutomationId));
        Assert.All(items, item => Assert.Equal(ListItemControlType, item.CurrentControlType));
        Assert.False(list.CanSelectMultiple);

        items[0].Select();

        Assert.True(SpinWait.SpinUntil(() => _window.Run(() => shell.CurrentPageKey) == "library", Wait));
        Assert.True(SpinWait.SpinUntil(() => items[0].IsSelected, Wait));
        Assert.Equal(["Library"], list.Selection.Select(item => item.CurrentName));
    }

    UiaElement? FindFirst(UiaElement root, int controlType)
    {
        foreach (var child in _client.Children(root))
        {
            if (child.CurrentFrameworkId != "Darkraise")
                continue;
            if (child.CurrentControlType == controlType)
                return child;
            if (FindFirst(child, controlType) is { } found)
                return found;
        }
        return null;
    }
}
