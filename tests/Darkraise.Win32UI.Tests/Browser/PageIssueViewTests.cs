using Darkraise.Browser.Model;
using Darkraise.Samples.WebViewer;
using Darkraise.Web;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests.Browser;

// The panel that the browser shares with the viewer, as the browser uses it; WebViewerViewTests has the rest.
[Collection("ThemeManager")]
public sealed class PageIssueViewTests
{
    public PageIssueViewTests() => ThemeManager.Initialize();

    [Fact]
    public void The_browser_names_its_button_cleans_the_texts_and_offers_to_allow_a_site()
    {
        var allow = new Button { Text = "Allow for this site" };
        using var view = new PageIssueView(new Panel(), "Copy report")
        {
            ToShown = DisplayText.Line,
            ActionFor = item => item.Kind == PageIssueKind.LocalNetwork ? allow : null,
        };
        Assert.False(view.Strip.Visible);

        view.Show(
            PageReport.Empty,
            [
                new(PageIssueSeverity.NotShown, PageIssueKind.LocalNetwork, "http://192.168.0.1/ was not\u202E asked", null, 1),
                new(PageIssueSeverity.NotShown, PageIssueKind.Script, "TypeError", null, 1),
            ]
        );

        Assert.True(view.Strip.Visible);
        Control[] all = [.. All(view)];
        Assert.Contains(all, control => control is Button { Text: "Copy report" });
        Assert.Contains(all, control => control is Label { Text: "http://192.168.0.1/ was not asked" });
        Assert.Single(all, control => control == allow);
        Assert.Contains("was not\u202E asked", view.IssuesText());
    }

    private static IEnumerable<Control> All(Control root) =>
        root is ContainerControl container ? container.Children.SelectMany(All).Prepend(root) : [root];
}
