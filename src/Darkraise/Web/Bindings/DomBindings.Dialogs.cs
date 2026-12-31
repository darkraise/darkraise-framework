using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

// What the window asks its user or its host for, and what is at a point of the page. Each waits for the user, or needs an
// action of theirs, as the page decides.
internal sealed partial class DomBindings
{
    private static readonly WebAddress AnyFile = WebAddress.Parse("file:///", null)!;

    private void AddDialogs()
    {
        JsObject global = Realm.GlobalObject;
        Method(global, "confirm", 0, static (realm, _, arguments) => Of(realm).Page.Confirm(OptionalText(realm, arguments, 0)));
        Method(
            global,
            "prompt",
            0,
            static (realm, _, arguments) =>
            {
                string message = OptionalText(realm, arguments, 0);
                if (Of(realm).Page.Prompt(message, OptionalText(realm, arguments, 1)) is not { } text)
                    return JsValue.Null;
                Heap.Allocate(Heap.StringBytes(text.Length));
                return text;
            }
        );
        Method(
            global,
            "print",
            0,
            static (realm, _, _) =>
            {
                Of(realm).Page.Print();
                return JsValue.Undefined;
            }
        );
        Method(
            global,
            "stop",
            0,
            static (realm, _, _) =>
            {
                Of(realm).Page.StopLoading();
                return JsValue.Undefined;
            }
        );
        Method(global, "open", 0, static (realm, _, arguments) => Of(realm).OpenWindow(realm, arguments));
    }

    // Of a document and of a shadow root.
    private void AddElementsAt(JsObject p)
    {
        Method(
            p,
            "elementFromPoint",
            2,
            static (realm, self, arguments) =>
            {
                IReadOnlyList<HtmlElement> found = ElementsAt(realm, self, arguments, "elementFromPoint");
                return found.Count > 0 ? Of(realm).Wrap(found[0]) : JsValue.Null;
            }
        );
        Method(
            p,
            "elementsFromPoint",
            2,
            static (realm, self, arguments) =>
            {
                DomBindings dom = Of(realm);
                IReadOnlyList<HtmlElement> found = ElementsAt(realm, self, arguments, "elementsFromPoint");
                return new JsArray(realm.ArrayPrototype, [.. found.Select(element => dom.Wrap(element))]).AsValue();
            }
        );
    }

    private static string OptionalText(Realm realm, ReadOnlySpan<JsValue> arguments, int index) =>
        Argument(arguments, index) is { IsUndefined: false } given ? Text(realm, given) : "";

    // The page that the target names in this window, else null: a page never holds another window.
    private JsValue OpenWindow(Realm realm, ReadOnlySpan<JsValue> arguments)
    {
        string href = OptionalText(realm, arguments, 0);
        string target = OptionalText(realm, arguments, 1);
        if (href.Length > 0 && WebAddress.Parse(href, AnyFile) is null)
            throw Error("SyntaxError", "open", "Window", $"Unable to open a window with invalid URL '{href}'.");
        if (target.Length == 0)
            target = "_blank";
        if (Page.WindowFor(target) is not { } window)
        {
            string features = OptionalText(realm, arguments, 2);
            Page.Open(href, AsciiLower(features).Split(',', ' ', '=').Contains("noreferrer"));
            return JsValue.Null;
        }
        if (href.Length > 0 && ReferenceEquals(window, Page.Window))
            Page.Navigate(href);
        else if (href.Length > 0)
            Page.Lead(window, href);
        return WindowOf(window);
    }

    private static IReadOnlyList<HtmlElement> ElementsAt(
        Realm realm,
        JsValue self,
        ReadOnlySpan<JsValue> arguments,
        string method
    )
    {
        HtmlNode tree = TreeThis(self);
        string type = tree is HtmlDocument ? "Document" : "ShadowRoot";
        RequireArguments(arguments, 2, method, type);
        double x = Operations.ToNumber(realm, arguments[0]);
        double y = Operations.ToNumber(realm, arguments[1]);
        if (!double.IsFinite(x) || !double.IsFinite(y))
            throw JsException.Type($"Failed to execute '{method}' on '{type}': The provided double value is non-finite.");
        DomBindings dom = Of(realm);
        if (!(tree is HtmlDocument ? ReferenceEquals(tree, dom.Document) : IsInPage(tree)))
            return [];
        // What stands in a shadow tree that this one does not hold is its host here.
        IReadOnlyList<HtmlElement> found = dom.Page.ElementsAt((float)x, (float)y);
        return dom.Document.HasShadowTrees
            ? [.. found.Select(element => (HtmlElement)Retarget(element, tree)).Distinct()]
            : found;
    }
}
