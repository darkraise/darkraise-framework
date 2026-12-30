namespace Darkraise.Win32UI.Builder;

using Darkraise.Layout.Text;
using Darkraise.Web;
using Darkraise.Web.Networking;
using Darkraise.Win32UI.Controls.Web;

/// <summary>Fluent builder for <see cref="WebView"/>.</summary>
public class WebViewBuilder : ViewBuilder<WebView, WebViewBuilder>
{
    /// <summary>Starts a <see cref="WebView"/> with no page.</summary>
    public WebViewBuilder()
        : base(new WebView()) { }

    /// <summary>Shows the HTML file at a path.</summary>
    public WebViewBuilder Source(string path)
    {
        Control.Source = path;
        return this;
    }

    /// <summary>Shows markup, reading its linked files relative to a directory.</summary>
    public WebViewBuilder Html(string html, string baseDirectory)
    {
        Control.LoadHtml(html, baseDirectory);
        return this;
    }

    /// <summary>Sets the zoom, from 0.25 to 5.</summary>
    public WebViewBuilder Zoom(double zoom)
    {
        Control.Zoom = zoom;
        return this;
    }

    /// <summary>Sets whether the page reloads when its files change on disk.</summary>
    public WebViewBuilder AutoReload(bool autoReload = true)
    {
        Control.AutoReload = autoReload;
        return this;
    }

    /// <summary>Sets how text is measured; null measures through DirectWrite.</summary>
    public WebViewBuilder TextMeasurer(ITextMeasurer? measurer)
    {
        Control.TextMeasurer = measurer;
        return this;
    }

    /// <summary>Sets what the page reaches web servers through; without it the view reads no network.</summary>
    public WebViewBuilder Network(IPageNetwork? network)
    {
        Control.Network = network;
        return this;
    }

    /// <summary>Handles a file that the view was led to, whose open answer the handler saves and disposes.</summary>
    public WebViewBuilder OnDownloadRequested(EventHandler<WebDownloadRequestedEventArgs> handler)
    {
        Control.DownloadRequested += handler;
        return this;
    }

    /// <summary>Handles a link, a form or a script that leaves the page.</summary>
    public WebViewBuilder OnNavigationRequested(EventHandler<WebNavigationEventArgs> handler)
    {
        Control.NavigationRequested += handler;
        return this;
    }

    /// <summary>Handles a page's script that asks to print it.</summary>
    public WebViewBuilder OnPrintRequested(EventHandler handler)
    {
        Control.PrintRequested += handler;
        return this;
    }

    /// <summary>Handles a page that could not be loaded.</summary>
    public WebViewBuilder OnLoadFailed(EventHandler<WebLoadFailedEventArgs> handler)
    {
        Control.LoadFailed += handler;
        return this;
    }
}
