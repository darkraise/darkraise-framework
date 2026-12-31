using Darkraise.Scripting;
using Darkraise.Web.Bindings;

namespace Darkraise.Web;

// The end of a page: its scripts are told, and may send a last word that outlives it (navigator.sendBeacon, keepalive).
public sealed partial class WebPage
{
    private bool _isLeaving;

    // The host's box is open, which runs the window's messages; of the page of the window.
    private bool _isAsked;

    // Nobody is asked while a box is open: what a page or the host wants meanwhile is refused.
    private T Ask<T>(Func<T> question, T refused)
    {
        WebPage root = Root;
        if (root._isAsked)
            return refused;
        root._isAsked = true;
        try
        {
            return question();
        }
        finally
        {
            root._isAsked = false;
        }
    }

    // The scripts are asked before another page is loaded in the place of this one (beforeunload, HTML §7.5.1), and those of
    // its frames. One that wants to keep the user has the host ask once for each act, and only where the user ever acted.
    private bool MayLeave(WebNavigation navigation)
    {
        if (_isLeaving || IsTreeBusy || navigation.DownloadName is not null || _current is not { } page)
            return true;
        if (Root._isAsked)
            return false;
        if (!AsksToStay(page) || !IsLive(page))
            return !_disposed;
        if (!page.WasActivated)
            return true;
        if (navigation.Act?.MayLeave is { } said)
            return said;
        string address = Root._current?.Identity.Address ?? "";
        bool mayLeave = Ask(() => _host.ConfirmLeave(address), refused: false);
        if (navigation.Act is { } act)
            act.MayLeave = mayLeave;
        return mayLeave && !_disposed;
    }

    private bool AsksToStay(Load page)
    {
        TimeSpan until = _host.Now + _options.Limits.LayoutTimeout;
        _isLeaving = true;
        bool asks = false;
        try
        {
            asks = page.Scripting?.AsksToStay() == true;
            foreach (PageFrame frame in page.Frames.ToArray())
                if (IsLive(page) && !frame.IsGone && _host.Now < until && frame.Page._current is { } inner)
                    asks |= frame.Page.AsksToStay(inner);
        }
        finally
        {
            _isLeaving = false;
            (_leaving, _printing) = (null, null);
        }
        return asks;
    }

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
