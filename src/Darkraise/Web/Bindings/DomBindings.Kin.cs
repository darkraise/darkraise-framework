using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

// A page and the blank frames that it made hold each other's nodes. Each document has bindings of its own, in a realm of its
// own, and whatever is done to a node is done by those of its document: of a member's receiver, of a node to wrap, and of one
// that goes from one document to another.
internal sealed partial class DomBindings
{
    /// <summary>Gets those of the page that the scripts share objects with each other in, itself among them.</summary>
    public List<DomBindings> Kin { get; }

    private int _made;

    private bool IsKin(DomBindings other) => ReferenceEquals(other.Realm.Agent, Realm.Agent);

    private DomBindings HomeOf(HtmlNode node) =>
        Realm.Agent.IsShared
        && (node as HtmlDocument ?? node.OwnerDocument)?.MutationObserver is IDomObserver { Dom: var home }
        && IsKin(home)
            ? home
            : this;

    private static NativeCall AtHome(NativeCall call) =>
        (realm, self, arguments) =>
            realm.Agent.IsShared
            && self.ObjectOrNull is DomNode { Dom.Realm: var home }
            && ReferenceEquals(home.Agent, realm.Agent)
                ? call(home, self, arguments)
                : call(realm, self, arguments);

    // Takes a node out of its parent, which may be in the document of another realm: what its custom elements are owed there is
    // due at once.
    private void Detach(HtmlNode node)
    {
        if (node.ParentNode is not { } parent)
            return;
        DomBindings from = HomeOf(node);
        int due = from._reacting.Count;
        parent.RemoveChild(node);
        if (!ReferenceEquals(from, this) && from._reacting.Count > due)
            from.React(due);
    }

    // The nodes of a tree that comes from the document of another realm are this one's from now on, with the objects that
    // scripts have for them.
    private void TakeHome(HtmlNode root)
    {
        var trees = new Stack<HtmlNode>([root]);
        while (trees.TryPop(out HtmlNode? tree))
            foreach (HtmlNode node in FlatTree.ComposedDescendants(tree))
            {
                Heap.Step();
                if (node.RuntimeData is DomNode wrapper)
                    wrapper.MoveTo(this);
                if (node is HtmlElement { CreatedTemplateContent: { } content })
                    trees.Push(content);
            }
    }

    /// <summary>The page shows another document, or is gone: its scripts end, and no other's reach anything new through it.</summary>
    public void Leave(bool isGone)
    {
        Kin.Remove(this);
        if (isGone)
            _windows.Remove(Page.Window);
        else if (Realm.GlobalThis is DomWindow window)
            window.Hide();
        Engine.LeaveAgent();
    }
}

/// <summary>What is told of a document's changes, and so whose document it is.</summary>
internal interface IDomObserver
{
    /// <summary>Gets the bindings.</summary>
    DomBindings Dom { get; }
}
