using Darkraise.Scripting;
using Darkraise.Web.Bindings;

namespace Darkraise.Web;

// The end of a page: its scripts are told, and may send a last word that outlives it (navigator.sendBeacon, keepalive).
public sealed partial class WebPage
{
    private bool _isLeaving;

    // What the scripts ask for now leads nowhere: no message, no other page.
    private void TellLeaving(Load page)
    {
        if (_isLeaving || IsBusy || page.Scripting?.Dom is not { IsRunnable: true } dom)
            return;
        _isLeaving = true;
        try
        {
            dom.PageHides();
        }
        finally
        {
            _isLeaving = false;
            (_leaving, _printing) = (null, null);
        }
    }

    private void StopFromScript(Load page)
    {
        if (!IsLive(page))
            return;
        if (IsUserLeaving)
            Stop(page);
        else
            StopLoading();
    }

    private sealed partial class PageScripting
    {
        public void StopLoading() => _page.StopFromScript(_load);
    }
}
