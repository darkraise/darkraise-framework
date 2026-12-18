using Darkraise.Imaging.Testing;
using Darkraise.Layout.Text;
using Darkraise.Samples.WebViewer;
using Darkraise.Text.Fonts;
using Darkraise.Web;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

// The web viewer's view (samples/Shared/WebViewer) driven without a window, as WebViewHarness drives a WebView.
[Collection("ThemeManager")]
public sealed class WebViewerViewTests : IDisposable
{
    private readonly ManualWebHost _host = new();
    private readonly WebViewerView _view;
    private int _loaded;
    private int _failed;

    public WebViewerViewTests()
    {
        ThemeManager.Initialize();
        _view = new WebViewerView();
        _view.Page.Host = _host;
        _view.Page.TextMeasurer = new FontFileTextMeasurer(
            FontFile.Load(File.ReadAllBytes(VerificationAssets.Path("webview/WebBox.ttf"))).Faces[0]
        );
        _view.Page.Loaded += (_, _) => _loaded++;
        _view.Page.LoadFailed += (_, _) => _failed++;
        _view.ArrangeOverride(new Rectangle(0, 0, 800, 560));
    }

    public void Dispose() => _view.Dispose();

    private static string PagePath(string name) => VerificationAssets.Path($"webview/pages/{name}");

    private void Open(string path)
    {
        _view.Open(path);
        do
        {
            _host.RunUntilIdle();
            _view.Page.Pump();
        } while (_host.PendingCount > 0);
    }

    [Fact]
    public void Pages_keep_loading_after_the_strip_the_panel_and_a_missing_file()
    {
        Open(PagePath("gallery-grid.html"));
        Assert.Equal(1, _loaded);
        Assert.NotEmpty(_view.Issues);

        _view.PanelOpen = true;
        _view.PanelOpen = false;
        Open(Path.Combine(Path.GetDirectoryName(PagePath("gallery-grid.html"))!, "no-such-page.html"));
        Assert.Equal(1, _failed);

        Open(PagePath("review-notes.html"));

        Assert.False(_view.Page.IsDisposed);
        Assert.Equal(2, _loaded);
        Assert.Equal(PagePath("review-notes.html"), _view.Page.Source);
    }
}
