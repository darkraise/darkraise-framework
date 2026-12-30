using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;

namespace Darkraise.Web;

// Links with a download attribute: the bytes of an object URL or a data: address go to the host, which asks the user where
// to save them. Everything else about them is refused and reported; no script is told how it went.
public sealed partial class WebPage
{
    // A file was asked for since the user last pressed a button or a key: letting it go again, or holding a key, is no
    // other act and saves no second file.
    private bool _downloadSpent;

    // A file is read or asked about.
    private bool _isDownloading;

    // Whether a click on a link is one that saves its file, or would: the link then leads nowhere.
    private bool Downloads(Load page, HtmlElement link, bool byScript)
    {
        if (link.GetAttributeValue("download") is not { } name || link.GetAttributeValue("href") is not { } href)
            return false;
        string? address = WebReference.ObjectOf(href);
        string reference = address is null ? WebAddress.Unbroken(href.Trim()) : "";
        if (address is null && !reference.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            return false;
        // The user's own click is one however long its listeners kept a message open.
        if (byScript && !HasActivation)
            RefuseDownload(page, "no click or key press led to it");
        else if (_downloadSpent)
            RefuseDownload(page, "a click or a key press saves one file");
        else if (_isDownloading)
            RefuseDownload(page, "another file is being saved");
        else if (address is null)
            Download(page, name, () => DataUri.Decode(WithoutFragment(reference), _options.Limits.MaxResourceBytes));
        // Its bytes are taken now: scripts revoke the address right after the click.
        else if (page.Scripting?.Dom.ObjectAt(address) is { } file)
            Download(page, name, () => file);
        else
            RefuseDownload(page, "its object URL was never made by this page, or it was revoked");
        return true;

        static string WithoutFragment(string reference)
        {
            int hash = reference.IndexOf('#');
            return hash < 0 ? reference : reference[..hash];
        }
    }

    private static void RefuseDownload(Load page, string reason) =>
        page.Runtime.Add(PageIssueKind.Script, $"A file was not saved: {reason}.", page.FileName);

    // The host is called when the script and the input have ended: its dialog may run a message loop.
    private void Download(Load page, string name, Func<ResourceLoadResult> read)
    {
        _downloadSpent = true;
        _activatedAt = null;
        _isDownloading = true;
        _host.RunBackground(() =>
        {
            ResourceLoadResult file;
            string suggested = "";
            try
            {
                file = read();
                if (file.IsLoaded)
                    suggested = DownloadName.Safe(name, file.MediaType ?? "");
            }
            // An exception that leaves background work ends the process.
            catch (Exception e)
            {
                file = ResourceLoadResult.Failed(ResourceFailure.Unreadable, e.Message);
            }
            _host.Post(Save);

            void Save()
            {
                // A script waits in the host's message box, whose message loop came here.
                if (IsBusy)
                {
                    _held.AddLast(new Held(null, () => _host.Post(Save), IsMove: false, TimeSpan.Zero));
                    return;
                }
                try
                {
                    if (_disposed || !IsLive(page))
                        return;
                    if (!file.IsLoaded)
                        RefuseDownload(page, char.ToLowerInvariant(file.Reason![0]) + file.Reason[1..].TrimEnd('.'));
                    else if (!_host.SaveFile(new WebFileDownload(suggested, file.MediaType ?? "", file.Content)))
                        RefuseDownload(page, "the program that shows the page saves no files");
                }
                finally
                {
                    _isDownloading = false;
                }
            }
        });
    }
}
