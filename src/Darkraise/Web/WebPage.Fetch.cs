using Darkraise.Web.Bindings;

namespace Darkraise.Web;

public sealed partial class WebPage
{
    private sealed partial class PageScripting
    {
        private ScriptRequests? _requests;

        public ScriptRequests? Requests =>
            _requests ??=
                _page._options.Network is { } network && Identity.HasNetwork
                    ? new ScriptRequests(
                        network,
                        _page._host,
                        _page._options.Limits,
                        exchange => Dom.Queue(exchange),
                        Report,
                        _page.Root._outliving,
                        _load.Token
                    )
                    : null;
    }
}
