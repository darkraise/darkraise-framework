using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;

namespace Darkraise.Web;

// Links with a download attribute: the bytes of an object URL or a data: address go to the host, which asks the user where
// to save them, and what is at an address of the page's own site is a navigation (WebPage.Navigation.cs). Everything else
// about them is refused and reported; no script is told how it went.
public sealed partial class WebPage
{
    // A file is read or asked about.
    private bool _isDownloading;

    // Whether a click on a link is one that saves its file, or would: the link then leads nowhere.
    private bool Downloads(Load page, HtmlElement link, bool byScript)
    {
        if (link.GetAttributeValue("download") is not { } name || link.GetAttributeValue("href") is not { } href)
            return false;
        string? address = WebReference.ObjectOf(href);
        string reference = address is null ? WebAddress.Unbroken(href) : "";
        if (address is null && !reference.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            return false;
        if (!MaySave(page, byScript))
            return true;
        if (address is null)
            Download(page, name, byScript, () => DataUri.Decode(WithoutFragment(reference), _options.Limits.MaxResourceBytes));
        // Its bytes are taken now: scripts revoke the address right after the click.
        else if (page.Scripting?.Dom.ObjectAt(address) is { } file)
            Download(page, name, byScript, () => file);
        else
            RefuseDownload(page, "its object URL was never made by this page, or it was revoked");
        return true;

        static string WithoutFragment(string reference)
        {
            int hash = reference.IndexOf('#');
            return hash < 0 ? reference : reference[..hash];
        }
    }

    // Whether a click may save a file, of the page or of its site: one for each time the user presses a button or a key. The
    // user's own click is one however long its listeners kept a message open.
    private bool MaySave(Load page, bool byScript)
    {
        string? reason =
            !page.Allows.HasFlag(SandboxAllows.Downloads) ? Sandboxed
            : byScript && !HasActivation ? "no click or key press led to it"
            : Act.HasSavedFile ? "a click or a key press saves one file"
            : _isDownloading ? "another file is being saved"
            : null;
        if (reason is not null)
            RefuseDownload(page, reason);
        return reason is null;
    }

    // The user's own click on a link to a file of the page's site.
    private bool TakesSave(Load page)
    {
        if (!MaySave(page, byScript: false))
            return false;
        Act.HasSavedFile = true;
        SpendActivation();
        return true;
    }

    private static void RefuseDownload(Load page, string reason) =>
        page.Runtime.Add(PageIssueKind.Script, $"A file was not saved: {reason}.", page.FileName);

    // The host is called when the script and the input have ended: its dialog may run a message loop.
    private void Download(Load page, string name, bool byScript, Func<ResourceLoadResult> read)
    {
        Act.HasSavedFile = true;
        SpendActivation();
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
                    else if (!_host.SaveFile(new WebFileDownload(suggested, file.MediaType ?? "", file.Content, !byScript)))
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
