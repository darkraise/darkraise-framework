using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;
using Darkraise.Web.Networking;

namespace Darkraise.Web;

// A page reaches into the blank frames that it made itself, and into no others: the element stands in its document, nobody but
// the page led the frame anywhere, or the blank document there did, and neither the page nor the frame is in a sandbox that takes its
// origin or its scripts away. The blank document has an engine of its own that shares the agent of the page's (Scripting, "Engines
// whose scripts share objects"): one task, one heap, one time. Its identity is made of the page's, so it can do nothing that the page cannot.
// The right ends with the document: what scripts keep of it stays with a page that is no longer shown.
public sealed partial class WebPage
{
    /// <summary>Gets the bindings of a blank frame that the scripts of a realm may reach into; null for any other page.</summary>
    internal DomBindings? ReachedFrom(Realm realm) =>
        _place is { Owner: { _current: { Scripting.Engine.Realm.Agent: var agent } around } owner } place
        && ReferenceEquals(agent, realm.Agent)
            ? owner.Reach(around, place)
            : null;

    /// <summary>Gets the element of this frame for a script that the page around it shares objects with.</summary>
    internal JsValue ElementFor(Realm realm) =>
        _place is { IsGone: false, Owner.Dom: { } around } place
        && ReferenceEquals(around.Realm.Agent, realm.Agent)
        && ReferenceEquals(Dom?.Realm, realm)
            ? around.Wrap(place.Element)
            : JsValue.Null;

    private DomBindings? Reach(Load page, PageFrame frame)
    {
        WebPage inner = frame.Page;
        if (inner._current is { } shown)
            return shown.IsBlank ? shown.Scripting?.Dom : null;
        const SandboxAllows Needed = SandboxAllows.SameOrigin | SandboxAllows.Scripts;
        if (
            frame is not { IsGone: false, IsOwn: true, IsAwaited: false, Notice: null }
            || inner._loading is not null
            || (page.Allows & frame.Allows & Needed) != Needed
            || !IsLive(page)
            || page.Scripting?.Engine.StoppedBy is not null
            || !frame.HasShown && !IsBlank(frame.Element)
        )
            return null;
        try
        {
            inner.MakeBlank(Asks(page, frame, "about:blank"), page.Identity);
        }
        catch
        {
            inner.Release();
            throw;
        }
        return inner.Dom;
    }

    private static bool IsBlank(HtmlElement element) =>
        !element.HasAttribute("srcdoc")
        && WebAddress.Unbroken(element.GetAttributeValue("src") ?? "") is var source
        && (source.Length == 0 || source.Equals("about:blank", StringComparison.OrdinalIgnoreCase));

    // At once, inside of the script that asks: there is nothing to read.
    private void MakeBlank(WebNavigation navigation, PageIdentity around)
    {
        Load load = Begin(navigation, new HistoryDocument(), isShown: false, navigation.Address, default, isBlank: true);
        Identify(load, PageIdentity.OfInherited(around, navigation.Address, PlaceOf(load.Allows)));
        HtmlDocument document = HtmlDocument.Parse("", ParserOptionsOf(load));
        load.TakePart(Root._frameDocuments, document);
        Start(load, document);
        Complete(load);
        // More than the objects that its scripts see, which count by themselves.
        Heap.Allocate(BlankBytes);
    }

    private const int BlankBytes = 256 * 1024;

    // What a script that ran still held of the documents that went meanwhile is closed.
    private void CloseLeft()
    {
        Load[] left = [.. _closing];
        _closing.Clear();
        foreach (Load load in left)
            load.Close();
    }
}
