using System.Buffers;
using Darkraise.Css;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing;

namespace Darkraise.Web.Bindings;

// Element's and HTMLElement's members: attributes, markup, classes, data, style, geometry, scrolling, focus and click.
internal sealed partial class DomBindings
{
    // What Chrome makes of one parsed node, about: what is left of the task's memory caps how many a text may make.
    private const int ParsedNodeBytes = 256;

    private JsObject _tokenListPrototype = null!;
    private JsObject _stringMapPrototype = null!;
    private JsObject _rectPrototype = null!;
    private JsObject _rectListPrototype = null!;

    private void AddElementMembers()
    {
        AddTokenList();
        _stringMapPrototype = new JsObject(Realm.ObjectPrototype);
        Interface("DOMStringMap", _stringMapPrototype, null, null);
        AddGeometry();

        JsObject p = ElementPrototype;
        Reflect(p, "id");
        Reflect(p, "className", "class");
        Getter(
            p,
            "classList",
            static (realm, self, _) => Of(realm).TokensOf(ElementWrapper(self)).AsValue(),
            static (realm, self, arguments) =>
            {
                SetAttribute(ElementThis(self), "class", Text(realm, Argument(arguments, 0)));
                return JsValue.Undefined;
            }
        );
        AddAttributes(p);
        AddMarkup(p);
        AddGeometry(p);
        AddScrolling(p);
        AddPopovers(HtmlElementPrototype);

        p = HtmlElementPrototype;
        Getter(
            p,
            "dataset",
            static (realm, self, _) =>
            {
                DomNode node = ElementWrapper(self);
                return (node.Dataset ??= new DomDataset(Of(realm)._stringMapPrototype, Of(realm), ElementThis(self))).AsValue();
            }
        );
        Getter(
            p,
            "style",
            static (realm, self, _) => Of(realm).StyleOf(ElementWrapper(self)).AsValue(),
            static (realm, self, arguments) =>
            {
                Of(realm).StyleOf(ElementWrapper(self)).CssText = Text(realm, Argument(arguments, 0));
                return JsValue.Undefined;
            }
        );
        Getter(
            p,
            "hidden",
            static (_, self, _) =>
                ElementThis(self).GetAttributeValue("hidden") is not { } value ? JsValue.False
                : value.Equals("until-found", StringComparison.OrdinalIgnoreCase) ? "until-found"
                : JsValue.True,
            static (_, self, arguments) =>
            {
                HtmlElement element = ElementThis(self);
                JsValue value = Argument(arguments, 0);
                if (value.IsString && value.AsString().Equals("until-found", StringComparison.OrdinalIgnoreCase))
                    SetAttribute(element, "hidden", "until-found");
                else if (Operations.ToBoolean(value))
                    SetAttribute(element, "hidden", "");
                else
                    element.RemoveAttribute("hidden");
                return JsValue.Undefined;
            }
        );
        ReflectBoolean(p, "inert");
        Reflect(p, "title");
        Reflect(p, "lang");
        ReflectNumber(p, "tabIndex", "tabindex", static e => DefaultTabIndex(e));
        Getter(p, "innerText", static (realm, self, _) => RenderedText.Of(Of(realm).Page, ElementThis(self)), SetInnerText);
        Getter(p, "outerText", static (realm, self, _) => RenderedText.Of(Of(realm).Page, ElementThis(self)), SetOuterText);
        Method(
            p,
            "focus",
            0,
            static (realm, self, arguments) =>
            {
                bool scroll = !(
                    Argument(arguments, 0).ObjectOrNull is { } options && Operations.ToBoolean(options.Get("preventScroll"))
                );
                Of(realm).Page.Focus(ElementThis(self), scroll);
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "blur",
            0,
            static (realm, self, _) =>
            {
                DomBindings dom = Of(realm);
                HtmlElement element = ElementThis(self);
                if (dom.Page.FocusedElement is { } focused && ReferenceEquals(Retarget(focused, element), element))
                    dom.Page.Focus(null, scroll: false);
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "click",
            0,
            static (realm, self, _) =>
            {
                Of(realm).ClickBy(ElementWrapper(self));
                return JsValue.Undefined;
            }
        );
        Method(
            ElementPrototype,
            "setPointerCapture",
            1,
            static (realm, self, arguments) =>
            {
                Of(realm).Page.CapturePointer(Of(realm).PointerArgument(self, arguments, "setPointerCapture"));
                return JsValue.Undefined;
            }
        );
        Method(
            ElementPrototype,
            "releasePointerCapture",
            1,
            static (realm, self, arguments) =>
            {
                DomBindings dom = Of(realm);
                if (ReferenceEquals(dom.Page.PointerCapture, dom.PointerArgument(self, arguments, "releasePointerCapture")))
                    dom.Page.CapturePointer(null);
                return JsValue.Undefined;
            }
        );
        Method(
            ElementPrototype,
            "hasPointerCapture",
            1,
            static (realm, self, arguments) =>
                Operations.ToNumber(realm, Argument(arguments, 0)) == PointerId
                && ReferenceEquals(Of(realm).Page.PointerCapture, ElementThis(self))
        );
    }

    // The one pointer there is: the mouse.
    internal const int PointerId = 1;

    private HtmlElement PointerArgument(JsValue self, ReadOnlySpan<JsValue> arguments, string method)
    {
        HtmlElement element = ElementThis(self);
        RequireArguments(arguments, 1, method, "Element");
        if (Operations.ToNumber(Realm, arguments[0]) != PointerId)
            throw Error("NotFoundError", method, "Element", "No active pointer with the given id is found.");
        return element;
    }

    // HTMLElement.click (HTML §6.6): not at a disabled control, nor again at an element whose click() is running.
    private void ClickBy(DomNode wrapper)
    {
        var element = (HtmlElement)wrapper.Node;
        if (wrapper.IsClicking || Css.Selectors.FormStates.CanBeDisabled(element) && Css.Selectors.FormStates.IsDisabled(element))
            return;
        wrapper.IsClicking = true;
        try
        {
            Page.Click(
                element,
                () =>
                    Dispatch(
                        Make(EventInterface.Pointer, "click", bubbles: true, cancelable: true, trusted: false, ("pointerId", -1)),
                        element
                    )
            );
        }
        finally
        {
            wrapper.IsClicking = false;
        }
    }

    private static int DefaultTabIndex(HtmlElement element) =>
        element.LocalName is "button" or "input" or "select" or "textarea" or "summary"
        || element.LocalName is "a" or "area" && element.HasAttribute("href")
            ? 0
            : -1;

    // Reflected attributes (HTML §2.6).

    private void Reflect(JsObject p, string name, string? attribute = null)
    {
        string key = attribute ?? name.ToLowerInvariant();
        Getter(
            p,
            name,
            (_, self, _) => ElementThis(self).GetAttributeValue(key) ?? "",
            (realm, self, arguments) =>
            {
                HtmlElement element = ElementThis(self);
                SetAttribute(element, key, CheckedProperty(realm, element, key, Argument(arguments, 0)));
                return JsValue.Undefined;
            }
        );
    }

    private void ReflectBoolean(JsObject p, string name, string? attribute = null)
    {
        string key = attribute ?? name.ToLowerInvariant();
        Getter(
            p,
            name,
            (_, self, _) => ElementThis(self).HasAttribute(key),
            (_, self, arguments) =>
            {
                HtmlElement element = ElementThis(self);
                SetFlag(element, key, Operations.ToBoolean(Argument(arguments, 0)));
                return JsValue.Undefined;
            }
        );
    }

    private void ReflectNumber(JsObject p, string name, string attribute, Func<HtmlElement, int> fallback) =>
        Getter(
            p,
            name,
            (_, self, _) =>
            {
                HtmlElement element = ElementThis(self);
                return WebPage.WholeNumber(element.GetAttributeValue(attribute)) ?? fallback(element);
            },
            (realm, self, arguments) =>
            {
                HtmlElement element = ElementThis(self);
                int number = Operations.ToInt32(Operations.ToNumber(realm, Argument(arguments, 0)));
                SetAttribute(element, attribute, number.ToString(System.Globalization.CultureInfo.InvariantCulture));
                return JsValue.Undefined;
            }
        );

    internal static void SetAttribute(HtmlElement element, string name, string value)
    {
        Heap.Allocate(Heap.HeaderBytes + Heap.StringBytes(name.Length) + Heap.StringBytes(value.Length));
        element.SetAttribute(name, value);
    }

    // The attributes keep their order, so removing one moves those after it.
    internal static void RemoveAttribute(HtmlElement element, string name)
    {
        Heap.Step(element.AttributeCount);
        element.RemoveAttribute(name);
    }

    private static void SetFlag(HtmlElement element, string name, bool value)
    {
        if (!value)
            RemoveAttribute(element, name);
        else if (!element.HasAttribute(name))
            SetAttribute(element, name, "");
    }

    private void AddAttributes(JsObject p)
    {
        Method(
            p,
            "getAttribute",
            1,
            static (realm, self, arguments) =>
            {
                HtmlElement element = ElementThis(self);
                RequireArguments(arguments, 1, "getAttribute", "Element");
                return element.GetAttributeValue(Text(realm, arguments[0])) is { } value ? value : JsValue.Null;
            }
        );
        Method(
            p,
            "hasAttribute",
            1,
            static (realm, self, arguments) =>
            {
                HtmlElement element = ElementThis(self);
                RequireArguments(arguments, 1, "hasAttribute", "Element");
                return element.HasAttribute(Text(realm, arguments[0]));
            }
        );
        Method(p, "hasAttributes", 0, static (_, self, _) => ElementThis(self).AttributeCount > 0);
        Method(
            p,
            "getAttributeNames",
            0,
            static (realm, self, _) =>
            {
                HtmlElement element = ElementThis(self);
                Heap.Step(element.AttributeCount);
                var names = new JsArray(realm.ArrayPrototype);
                foreach (HtmlAttribute attribute in element.Attributes)
                    names.Append(DomMarkup.NameOf(element, attribute));
                return names.AsValue();
            }
        );
        Method(
            p,
            "setAttribute",
            2,
            static (realm, self, arguments) =>
            {
                HtmlElement element = ElementThis(self);
                RequireArguments(arguments, 2, "setAttribute", "Element");
                string name = Of(realm).AttributeName(Text(realm, arguments[0]), "setAttribute");
                SetAttribute(
                    element,
                    name,
                    CheckedAttribute(realm, element, name, arguments[1], "Element", "setAttribute", isMethod: true)
                );
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "removeAttribute",
            1,
            static (realm, self, arguments) =>
            {
                HtmlElement element = ElementThis(self);
                RequireArguments(arguments, 1, "removeAttribute", "Element");
                RemoveAttribute(element, Text(realm, arguments[0]));
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "toggleAttribute",
            1,
            static (realm, self, arguments) =>
            {
                HtmlElement element = ElementThis(self);
                RequireArguments(arguments, 1, "toggleAttribute", "Element");
                string name = Of(realm).AttributeName(Text(realm, arguments[0]), "toggleAttribute");
                JsValue force = Argument(arguments, 1);
                bool value = force.IsUndefined ? !element.HasAttribute(name) : Operations.ToBoolean(force);
                SetFlag(element, name, value);
                return value;
            }
        );
        AddNamespacedAttributes(p);
    }

    internal static readonly SearchValues<char> NotInAttributeNames = SearchValues.Create(" \t\n\f\r\0/=>");

    private string AttributeName(string name, string method)
    {
        if (name.Length == 0 || name.AsSpan().ContainsAny(NotInAttributeNames))
            throw Error("InvalidCharacterError", method, "Element", $"'{name}' is not a valid attribute name.");
        return AsciiLower(name);
    }

    // Markup.

    private void AddMarkup(JsObject p)
    {
        Getter(
            p,
            "innerHTML",
            static (_, self, _) =>
                IsXml(ElementThis(self)) ? XmlMarkup.Inner(ElementThis(self)) : DomMarkup.Inner(ElementThis(self)),
            static (realm, self, arguments) =>
            {
                HtmlElement element = ElementThis(self);
                JsValue value = Argument(arguments, 0);
                string markup = Checked(realm, value.IsNull ? "" : value, TrustedKind.Html, "Element", "innerHTML");
                DomBindings dom = Of(realm);
                HtmlNode target = element.TemplateContent ?? (HtmlNode)element;
                HtmlDocumentFragment parsed = dom.Parse(markup, element, RunsScriptsIn(target));
                dom.ReplaceAll(target, parsed.FirstChild is null ? null : parsed);
                return JsValue.Undefined;
            }
        );
        Getter(
            p,
            "outerHTML",
            static (_, self, _) =>
                IsXml(ElementThis(self)) ? XmlMarkup.Outer(ElementThis(self)) : DomMarkup.Outer(ElementThis(self)),
            static (realm, self, arguments) =>
            {
                HtmlElement element = ElementThis(self);
                string markup = Checked(realm, Argument(arguments, 0), TrustedKind.Html, "Element", "outerHTML");
                DomBindings dom = Of(realm);
                if (element.ParentNode is not { } parent)
                    return JsValue.Undefined;
                if (parent is HtmlDocument)
                    throw realm.DomException(
                        "NoModificationAllowedError",
                        "Failed to set the 'outerHTML' property on 'Element': This element's parent is a Document, which may not be modified."
                    );
                HtmlElement context = parent as HtmlElement ?? (parent.OwnerDocument ?? dom.Document).CreateElement("body");
                dom.Replace(parent, element, dom.Parse(markup, context, RunsScriptsIn(parent)), "outerHTML", "Element");
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "insertAdjacentHTML",
            2,
            static (realm, self, arguments) =>
            {
                HtmlElement element = ElementThis(self);
                RequireArguments(arguments, 2, "insertAdjacentHTML", "Element");
                string where = Text(realm, arguments[0]).ToLowerInvariant();
                string markup = Checked(realm, arguments[1], TrustedKind.Html, "Element", "insertAdjacentHTML", isMethod: true);
                Of(realm).InsertAdjacent(element, where, markup);
                return JsValue.Undefined;
            }
        );
    }

    private void InsertAdjacent(HtmlElement element, string where, string markup)
    {
        const string Method = "insertAdjacentHTML";
        bool outside = where is "beforebegin" or "afterend";
        if (!outside && where is not ("afterbegin" or "beforeend"))
            throw Error(
                "SyntaxError",
                Method,
                "Element",
                $"The value provided ('{where}') is not one of 'beforeBegin', 'afterBegin', 'beforeEnd', or 'afterEnd'."
            );
        HtmlNode target = outside ? element.ParentNode! : element.TemplateContent ?? (HtmlNode)element;
        if (target is null or HtmlDocument)
            throw Error("NoModificationAllowedError", Method, "Element", "The element has no parent.");
        HtmlDocumentFragment parsed = Parse(markup, target as HtmlElement ?? element, RunsScriptsIn(target));
        HtmlNode? before = where switch
        {
            "beforebegin" => element,
            "afterbegin" => target.FirstChild,
            "afterend" => element.NextSibling,
            _ => null,
        };
        Insert(target, parsed, before, Method, "Element");
    }

    // Not in a document that only scripts see, which the content of a template is in too.
    private static bool RunsScriptsIn(HtmlNode place) => place.OwnerDocument is not { Inert: not null };

    // Parses markup as an element's children, held to the task's time and memory: the parser stops at as many nodes as
    // the memory left can hold, since misnested formatting can make far more nodes than the text has tags.
    private HtmlDocumentFragment Parse(
        string markup,
        HtmlElement context,
        bool runsScripts = true,
        bool allowsShadowTrees = false
    )
    {
        HtmlDocumentFragment fragment = Parsed(
            markup,
            runsScripts,
            (options, token) => HtmlParser.ParseFragmentInto(markup, context, options, token),
            static made => made.LimitsHit,
            allowsShadowTrees
        );
        Heap.Allocate(SubtreeSize(fragment));
        DetailsMade(fragment);
        if (runsScripts)
            UpgradeIn(fragment);
        return fragment;
    }

    private T Parsed<T>(
        string markup,
        bool runsScripts,
        Func<HtmlParserOptions, CancellationToken, T> parse,
        Func<T, HtmlParseLimits> limitsOf,
        bool allowsShadowTrees = false
    )
    {
        Heap.Allocate(2L * markup.Length);
        Heap.Step(markup.Length / 16);
        TimeSpan left = Realm.Interpreter.TimeLeft;
        if (left <= TimeSpan.Zero)
            throw Realm.Interpreter.TimedOut();
        long nodes = Math.Clamp(Realm.Heap.TaskBytesLeft / ParsedNodeBytes, 1, HtmlParser.DefaultOptions.MaxNodes);
        using var deadline = left == TimeSpan.MaxValue ? null : new CancellationTokenSource(left);
        T made;
        try
        {
            made = parse(
                new HtmlParserOptions
                {
                    MaxNodes = (int)nodes,
                    BrowserLineBreaks = true,
                    RunsScripts = runsScripts,
                    AllowsShadowTrees = allowsShadowTrees,
                },
                deadline?.Token ?? CancellationToken.None
            );
        }
        catch (OperationCanceledException)
        {
            throw Realm.Interpreter.TimedOut();
        }
        // A parse that used the nodes left to it reached the task's memory; the parser's own caps are reported.
        if (limitsOf(made).HasFlag(HtmlParseLimits.Nodes) && nodes < HtmlParser.DefaultOptions.MaxNodes)
            Heap.Allocate(Realm.Heap.TaskBytesLeft + 1);
        foreach (string message in ReportClassification.Of(limitsOf(made)))
            Page.Report(PageIssueKind.Limit, message);
        return made;
    }

    // DOMTokenList: classList, and an output's htmlFor.

    private void AddTokenList()
    {
        JsObject p = _tokenListPrototype = new JsObject(Realm.ObjectPrototype);
        Interface("DOMTokenList", p, null, null);
        Getter(p, "length", static (_, self, _) => TokensThis(self).Tokens.Count);
        Getter(
            p,
            "value",
            static (_, self, _) => TokensThis(self).Value,
            static (realm, self, arguments) =>
            {
                DomTokens list = TokensThis(self);
                SetAttribute(list.Element, list.Attribute, Text(realm, Argument(arguments, 0)));
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "item",
            1,
            static (realm, self, arguments) =>
            {
                List<string> tokens = TokensThis(self).Tokens;
                double index = Operations.ToIntegerOrInfinity(Operations.ToNumber(realm, Argument(arguments, 0)));
                return index >= 0 && index < tokens.Count ? tokens[(int)index] : JsValue.Null;
            }
        );
        Method(
            p,
            "contains",
            1,
            static (realm, self, arguments) =>
            {
                DomTokens list = TokensThis(self);
                RequireArguments(arguments, 1, "contains", "DOMTokenList");
                return list.Contains(Text(realm, arguments[0]));
            }
        );
        Method(p, "add", 0, static (realm, self, arguments) => Of(realm).ChangeTokens(self, arguments, add: true));
        Method(p, "remove", 0, static (realm, self, arguments) => Of(realm).ChangeTokens(self, arguments, add: false));
        Method(
            p,
            "toggle",
            1,
            static (realm, self, arguments) =>
            {
                DomTokens list = TokensThis(self);
                RequireArguments(arguments, 1, "toggle", "DOMTokenList");
                string token = Of(realm).Token(Text(realm, arguments[0]), "toggle");
                bool has = list.Contains(token);
                bool wanted = Argument(arguments, 1).IsUndefined ? !has : Operations.ToBoolean(arguments[1]);
                if (wanted != has)
                    list.Change(wanted ? tokens => tokens.Add(token) : tokens => tokens.Remove(token));
                return wanted;
            }
        );
        Method(
            p,
            "replace",
            2,
            static (realm, self, arguments) =>
            {
                DomTokens list = TokensThis(self);
                RequireArguments(arguments, 2, "replace", "DOMTokenList");
                string old = Of(realm).Token(Text(realm, arguments[0]), "replace");
                string token = Of(realm).Token(Text(realm, arguments[1]), "replace");
                if (!list.Contains(old))
                    return false;
                list.Change(tokens =>
                {
                    int at = tokens.IndexOf(old);
                    int other = tokens.IndexOf(token);
                    tokens[at] = token;
                    if (other >= 0 && other != at)
                        tokens.RemoveAt(Math.Max(at, other));
                });
                return true;
            }
        );
        Method(
            p,
            "supports",
            1,
            static (realm, self, arguments) =>
            {
                DomTokens list = TokensThis(self);
                RequireArguments(arguments, 1, "supports", "DOMTokenList");
                if (list.Attribute == "sandbox")
                    return Sandbox.Of(Text(realm, arguments[0])) != SandboxAllows.None;
                if (list.Attribute != "rel")
                    throw JsException.Type(
                        "Failed to execute 'supports' on 'DOMTokenList': DOMTokenList has no supported tokens."
                    );
                string token = Text(realm, arguments[0]).ToLowerInvariant();
                return list.Element.LocalName == "link"
                    ? token is "alternate" or "icon" or "modulepreload" or "preload" or "stylesheet"
                    : token is "noopener" or "noreferrer" or "opener";
            }
        );
        Method(p, "toString", 0, static (_, self, _) => TokensThis(self).Value);
        p.Add(Realm.SymbolIterator, Realm.ArrayValues, PropertyFlags.Hidden);
        foreach (string name in new[] { "forEach", "entries", "keys", "values" })
            p.Add(name, Realm.ArrayPrototype.Get(name), Operation);
    }

    private DomTokens TokensOf(DomNode wrapper) =>
        wrapper.ClassList ??= new DomTokens(_tokenListPrototype, (HtmlElement)wrapper.Node, "class");

    private static DomTokens TokensThis(JsValue self) =>
        self.ObjectOrNull as DomTokens ?? throw JsException.Type("Illegal invocation");

    private JsValue ChangeTokens(JsValue self, ReadOnlySpan<JsValue> arguments, bool add)
    {
        DomTokens list = TokensThis(self);
        var given = new List<string>(arguments.Length);
        foreach (JsValue argument in arguments)
            given.Add(Token(Text(Realm, argument), add ? "add" : "remove"));
        list.Change(tokens =>
        {
            foreach (string token in given)
            {
                Heap.Step(1 + tokens.Count);
                if (!add)
                    tokens.Remove(token);
                else if (!tokens.Contains(token))
                    tokens.Add(token);
            }
        });
        return JsValue.Undefined;
    }

    private string Token(string token, string method)
    {
        if (token.Length == 0)
            throw Error("SyntaxError", method, "DOMTokenList", "The token provided must not be empty.");
        if (token.IndexOfAny(AsciiWhitespace) >= 0)
            throw Error(
                "InvalidCharacterError",
                method,
                "DOMTokenList",
                $"The token provided ('{token}') contains HTML space characters, which are not valid in tokens."
            );
        return token;
    }

    private JsValue ClientRects(IEnumerable<LayoutRect> parts)
    {
        var list = new JsObject(_rectListPrototype);
        int count = 0;
        foreach (LayoutRect part in parts)
            list.Add(NumberFormatter.ToString(count++), Rect(part), PropertyFlags.Enumerable);
        list.Add("length", count, PropertyFlags.None);
        return list.AsValue();
    }

    // The boxes an element has: one, or for an inline one that holds text one for each line.
    private List<LayoutRect> PartsOf(HtmlElement element)
    {
        if (Page.Layout() is not { } layout || layout.BorderBox(element) is not { } whole)
            return [];
        if (BlockBox(element) is not null)
            return [whole];
        var texts = new Dictionary<HtmlTextNode, (int From, int To)>(ReferenceEqualityComparer.Instance);
        foreach (HtmlTextNode text in Walk(element).OfType<HtmlTextNode>())
        {
            Heap.Allocate(Heap.ObjectBytes);
            texts[text] = (0, text.Text.Length);
        }
        var parts = new List<LayoutRect>();
        foreach (LayoutRect part in TextBoxes.Of(layout, texts))
        {
            Heap.Step();
            JoinLine(parts, part);
        }
        return parts.Count < 2 ? [whole] : parts;
    }

    // Adds a text's box to those of an inline element's lines.
    private static void JoinLine(List<LayoutRect> lines, LayoutRect part)
    {
        if (lines.Count > 0 && lines[^1] is var last && part.Y < last.Bottom && last.Y < part.Bottom)
            lines[^1] = last.UnionShown(part);
        else
            lines.Add(part);
    }

    // The box of a drawn element of an inline svg in its own units (SVG 2 §4.6.4).
    private void AddShape(JsObject p) =>
        Method(
            p,
            "getBBox",
            0,
            static (realm, self, _) =>
            {
                DomBindings dom = Of(realm);
                return dom.Rect(dom.Page.Layout()?.ShapeBox(ElementThis(self)) ?? default);
            }
        );

    // Geometry, of the layout made when a member is read after a change (CSSOM View).

    private void AddGeometry(JsObject p)
    {
        Method(
            p,
            "getBoundingClientRect",
            0,
            static (realm, self, _) =>
            {
                DomBindings dom = Of(realm);
                return dom.Rect(dom.Page.Layout()?.BorderBox(ElementThis(self)) ?? default);
            }
        );
        _rectListPrototype = new JsObject(Realm.ObjectPrototype);
        Interface("DOMRectList", _rectListPrototype, null, null);
        Method(
            _rectListPrototype,
            "item",
            1,
            static (realm, self, arguments) =>
                self.ObjectOrNull is { } list
                && list.TryGetOwnProperty(Operations.ToPropertyKey(realm, Argument(arguments, 0)), out PropertyDescriptor found)
                    ? found.Value
                    : JsValue.Null
        );
        _rectListPrototype.Add(Realm.SymbolIterator, Realm.ArrayValues, PropertyFlags.Hidden);
        Method(p, "getClientRects", 0, static (realm, self, _) => Of(realm).ClientRects(Of(realm).PartsOf(ElementThis(self))));
        Number(p, "clientWidth", static (dom, e) => dom.ClientSize(e).Width);
        Number(p, "clientHeight", static (dom, e) => dom.ClientSize(e).Height);
        Number(p, "clientLeft", static (dom, e) => dom.BlockBox(e)?.Border.Left ?? 0);
        Number(p, "clientTop", static (dom, e) => dom.BlockBox(e)?.Border.Top ?? 0);
        Number(p, "scrollWidth", static (dom, e) => dom.ScrollSize(e).Width);
        Number(p, "scrollHeight", static (dom, e) => dom.ScrollSize(e).Height);

        Method(p, "checkVisibility", 0, static (realm, self, arguments) => Of(realm).IsRendered(ElementThis(self), arguments));

        p = HtmlElementPrototype;
        Number(p, "offsetWidth", static (dom, e) => dom.Page.Layout()?.UntransformedBox(e)?.Width ?? 0);
        Number(p, "offsetHeight", static (dom, e) => dom.Page.Layout()?.UntransformedBox(e)?.Height ?? 0);
        Number(p, "offsetLeft", static (dom, e) => dom.Offset(e).X);
        Number(p, "offsetTop", static (dom, e) => dom.Offset(e).Y);
        Getter(
            p,
            "offsetParent",
            static (realm, self, _) =>
            {
                DomBindings dom = Of(realm);
                HtmlElement element = ElementThis(self);
                return dom.Page.Layout() is { } layout ? dom.Wrap(OffsetParent(layout, element)) : JsValue.Null;
            }
        );
    }

    // A geometry member that rounds to whole CSS pixels.
    private void Number(JsObject p, string name, Func<DomBindings, HtmlElement, float> value) =>
        Getter(p, name, (realm, self, _) => Math.Floor(value(Of(realm), ElementThis(self)) + 0.5));

    // checkVisibility: whether an element is rendered, and, when the options ask, neither hidden nor transparent.
    private bool IsRendered(HtmlElement element, ReadOnlySpan<JsValue> arguments)
    {
        JsValue options = Argument(arguments, 0);
        if (options is { ObjectOrNull: null, IsUndefined: false, IsNull: false })
            throw JsException.Type(
                "Failed to execute 'checkVisibility' on 'Element': The provided value is not of type 'CheckVisibilityOptions'."
            );
        bool Asks(string name) => options.ObjectOrNull is { } bag && Operations.ToBoolean(bag.Get(name));
        bool opacity = Asks("checkOpacity") | Asks("opacityProperty");
        bool visibility = Asks("checkVisibilityCSS") | Asks("visibilityProperty");
        if (
            !IsInPage(element)
            || Page.StyleOf(element, null) is not { } own
            || own.Keyword(BoxStyles.Display) == "contents"
            || visibility && !own.IsVisible()
        )
            return false;
        DocumentLayout? layout = null;
        for (HtmlElement? e = element; e is not null; e = FlatTree.Parent(e))
        {
            Heap.Step();
            if (
                e != element
                && Page.StyleOf(e, null)?.Keyword(Containment.ContentVisibility) == "hidden"
                && (layout ??= Page.Layout())?.HidesContentOf(e) == true
            )
                return false;
            if (
                Page.StyleOf(e, null) is not { } style
                || style.Keyword(BoxStyles.Display) == "none"
                || opacity && style.OpacityOf() == 0
                || e.ParentElement is { LocalName: "details" } details && !details.HasAttribute("open") && !IsFirstSummary(e)
            )
                return false;
        }
        return true;
    }

    private static bool IsFirstSummary(HtmlElement element)
    {
        if (element.LocalName != "summary")
            return false;
        for (HtmlElement? before = PreviousElement(element); before is not null; before = PreviousElement(before))
        {
            Heap.Step();
            if (before.LocalName == "summary")
                return false;
        }
        return true;
    }

    private bool IsViewport(HtmlElement element) => ReferenceEquals(element, Document.DocumentElement);

    // An element's box, unless it is inline, whose client and scroll sizes are zero.
    private LayoutBox? BlockBox(HtmlElement element) =>
        Page.Layout()?.BoxOf(element) is { Kind: BoxKind.Block or BoxKind.Atomic } box ? box : null;

    private (float Width, float Height) ClientSize(HtmlElement element)
    {
        if (IsViewport(element))
            return Page.Layout() is { } layout ? (layout.ViewportWidth, layout.ViewportHeight) : default;
        return BlockBox(element) is { } box ? (box.ClientWidth, box.ClientHeight) : default;
    }

    private (float Width, float Height) ScrollSize(HtmlElement element)
    {
        if (Page.Layout() is not { } layout)
            return default;
        if (IsViewport(element))
            return (layout.ScrollWidth, layout.ScrollHeight);
        if (BlockBox(element) is not { } box)
            return default;
        // The box's content is walked, or measured: one long step, checked right after.
        ChargeText(layout, box);
        Realm.Interpreter.RequestCheck();
        return layout.ScrollSizeOf(box);
    }

    // A text area's text is measured whole before its scroll size is known, once for each text.
    private void ChargeText(DocumentLayout layout, LayoutBox box)
    {
        if (box.Replaced != ReplacedKind.TextArea || layout.IsMeasured(box) || Page.FieldOf(box.Element!) is not { } field)
            return;
        Heap.Allocate(16L * field.Value.Length);
        Heap.Step(field.Value.Length / 16);
        Realm.Interpreter.RequestCheck();
    }

    // The nearest positioned ancestor, or a table or cell above a static element, or the body; none for a fixed element,
    // the body itself and an element without a box. One in a shadow tree that the element is not in is left out.
    private static HtmlElement? OffsetParent(DocumentLayout layout, HtmlElement element)
    {
        if (layout.UntransformedBox(element) is null || element.LocalName is "body" or "html")
            return null;
        bool isFixed = layout.BoxOf(element)?.Position == "fixed";
        bool isStatic = layout.BoxOf(element)?.Position is null or "static";
        for (HtmlElement? e = FlatTree.Parent(element); e is not null; e = FlatTree.Parent(e))
        {
            Heap.Step();
            if (!ReferenceEquals(Retarget(e, element), e))
                continue;
            if (layout.BoxOf(e) is { } box && (box.HoldsFixed || !isFixed && box.Position != "static"))
                return e;
            if (e.LocalName == "body")
                return isFixed ? null : e;
            if (isStatic && e.LocalName is "td" or "th" or "table")
                return e;
        }
        return null;
    }

    // Where the border box stands from its offset parent's padding box, or from the document's start, with nothing
    // scrolled between them.
    private (float X, float Y) Offset(HtmlElement element)
    {
        if (Page.Layout() is not { } layout || layout.UntransformedBox(element) is not { } box)
            return default;
        HtmlElement? parent = OffsetParent(layout, element);
        float x = box.X;
        float y = box.Y;
        for (HtmlElement? e = FlatTree.Parent(element); e is not null; e = FlatTree.Parent(e))
        {
            Heap.Step();
            if (!IsViewport(e) && layout.ScrollerOf(e) is { } scroller)
                (x, y) = (x + scroller.ScrollX, y + scroller.ScrollY);
            if (ReferenceEquals(e, parent))
                break;
        }
        if (parent is null || parent.LocalName == "body" && layout.BoxOf(parent)?.Position is null or "static")
            return layout.BoxOf(element)?.Position == "fixed" ? (x, y) : (x + layout.ScrollX, y + layout.ScrollY);
        LayoutRect origin = layout.UntransformedBox(parent) ?? default;
        BoxEdges border = layout.BoxOf(parent)?.Border ?? default;
        return (x - origin.X - border.Left, y - origin.Y - border.Top);
    }

    // Scrolling.

    private void AddScrolling(JsObject p)
    {
        ScrollOffset(p, "scrollLeft", static offset => offset.X, static (offset, x) => (x, offset.Y));
        ScrollOffset(p, "scrollTop", static offset => offset.Y, static (offset, y) => (offset.X, y));
        Method(p, "scrollTo", 0, static (realm, self, arguments) => Of(realm).ScrollElement(self, arguments, relative: false));
        Method(p, "scroll", 0, static (realm, self, arguments) => Of(realm).ScrollElement(self, arguments, relative: false));
        Method(p, "scrollBy", 0, static (realm, self, arguments) => Of(realm).ScrollElement(self, arguments, relative: true));
        Method(
            p,
            "scrollIntoView",
            0,
            static (realm, self, arguments) =>
            {
                HtmlElement element = ElementThis(self);
                JsValue argument = Argument(arguments, 0);
                string block = "start";
                string inline = "nearest";
                if (argument.ObjectOrNull is { } options)
                {
                    block = Alignment(realm, options.Get("block"), block);
                    inline = Alignment(realm, options.Get("inline"), inline);
                }
                else if (!argument.IsUndefined && !Operations.ToBoolean(argument))
                    block = "end";
                if (Of(realm).BehaviorOf(arguments) is { } behavior)
                    Of(realm).Page.ScrollIntoView(element, block, inline, behavior);
                return JsValue.Undefined;
            }
        );
        // In no standard, but in Chrome and Safari: nothing moves for an element that is in view.
        Method(
            p,
            "scrollIntoViewIfNeeded",
            0,
            static (realm, self, arguments) =>
            {
                HtmlElement element = ElementThis(self);
                JsValue centred = Argument(arguments, 0);
                string align = centred.IsUndefined || Operations.ToBoolean(centred) ? "shown" : "nearest";
                Of(realm).Page.ScrollIntoView(element, align, align, ScrollBehavior.Auto);
                return JsValue.Undefined;
            }
        );
    }

    private static string Alignment(Realm realm, JsValue value, string fallback)
    {
        if (value.IsUndefined)
            return fallback;
        string text = Text(realm, value);
        return text is "start" or "center" or "end" or "nearest"
            ? text
            : throw JsException.Type(
                $"Failed to execute 'scrollIntoView' on 'Element': Failed to read the 'block' property from 'ScrollIntoViewOptions': The provided value '{text}' is not a valid enum value of type ScrollLogicalPosition."
            );
    }

    private (float X, float Y) ScrollOf(HtmlElement element)
    {
        if (Page.Layout() is not { } layout)
            return default;
        if (IsViewport(element))
            return Page.Scroll;
        if (layout.ScrollerOf(element) is not { } box)
            return default;
        if (box.Replaced != ReplacedKind.TextArea)
            return (box.ScrollX, box.ScrollY);
        // Its text may be shorter than when it was scrolled.
        ChargeText(layout, box);
        return (0, Math.Min(box.ScrollY, layout.ScrollLimit(layout.ScrollSizeOf(box).Height, box.ClientHeight)));
    }

    private void ScrollOffset(
        JsObject p,
        string name,
        Func<(float X, float Y), float> read,
        Func<(float X, float Y), float, (float X, float Y)> write
    ) =>
        Getter(
            p,
            name,
            (realm, self, _) => (double)read(Of(realm).ScrollOf(ElementThis(self))),
            (realm, self, arguments) =>
            {
                HtmlElement element = ElementThis(self);
                float value = Coordinate(realm, Argument(arguments, 0));
                DomBindings dom = Of(realm);
                (float x, float y) = write(dom.ScrollOf(element), value);
                dom.Page.ScrollTo(dom.IsViewport(element) ? null : element, x, y, ScrollBehavior.Auto);
                return JsValue.Undefined;
            }
        );

    private JsValue ScrollElement(JsValue self, ReadOnlySpan<JsValue> arguments, bool relative)
    {
        HtmlElement element = ElementThis(self);
        (float X, float Y) from = ScrollOf(element);
        if (BehaviorOf(arguments) is { } behavior && ScrollTarget(arguments, from, relative) is { } to)
            Page.ScrollTo(IsViewport(element) ? null : element, to.X, to.Y, behavior);
        return JsValue.Undefined;
    }
}

/// <summary>The words of an attribute, an element's classes for one: read from the attribute, which every change writes back.</summary>
internal sealed class DomTokens(JsObject prototype, HtmlElement element, string attribute) : JsObject(prototype)
{
    private string? _text;
    private List<string> _tokens = [];

    public HtmlElement Element => element;

    public string Attribute => attribute;

    public string Value => element.GetAttributeValue(attribute) ?? "";

    // The attribute's distinct words, in order.
    public List<string> Tokens
    {
        get
        {
            string text = Value;
            if (ReferenceEquals(text, _text))
                return _tokens;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            _tokens = [.. DomBindings.Words(text).Where(seen.Add)];
            _text = text;
            return _tokens;
        }
    }

    public bool Contains(string token)
    {
        List<string> tokens = Tokens;
        Heap.Step(tokens.Count);
        return tokens.Contains(token);
    }

    // DOM §7.1, the update steps: an absent attribute stays absent while no token is there.
    public void Change(Action<List<string>> change)
    {
        List<string> tokens = [.. Tokens];
        Heap.Allocate((long)tokens.Count * IntPtr.Size);
        change(tokens);
        if (tokens.Count == 0 && !element.HasAttribute(attribute))
            return;
        DomBindings.SetAttribute(element, attribute, string.Join(' ', tokens));
    }

    public override bool MayHaveIndices => true;

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Add(_tokens.Count * Heap.StringBytes(8) + 2L * (_text?.Length ?? 0));
        DomBindings.TraceTree(tracer, element);
    }

    public override bool TryGetOwnProperty(in PropertyKey key, out PropertyDescriptor descriptor)
    {
        if (key.TryGetIndex(out uint index) && index < Tokens.Count)
        {
            descriptor = PropertyDescriptor.Data(_tokens[(int)index], PropertyFlags.Enumerable | PropertyFlags.Configurable);
            return true;
        }
        return base.TryGetOwnProperty(key, out descriptor);
    }

    public override bool DefineOwnProperty(in PropertyKey key, in PropertyDescriptor descriptor) =>
        !key.TryGetIndex(out _) && base.DefineOwnProperty(key, descriptor);

    public override void CollectOwnKeys(List<PropertyKey> keys) =>
        OrderKeys(keys, Enumerable.Range(0, Tokens.Count).Select(i => (uint)i), null);
}

/// <summary>An element's <c>data-*</c> attributes as properties: <c>dataset.fullName</c> is <c>data-full-name</c>.</summary>
internal sealed class DomDataset(JsObject prototype, DomBindings dom, HtmlElement element) : JsObject(prototype)
{
    private const string Prefix = "data-";

    private static string AttributeOf(string name)
    {
        Heap.Allocate(Heap.StringBytes(2L * name.Length + Prefix.Length));
        var text = new System.Text.StringBuilder(Prefix, name.Length + 16);
        foreach (char c in name)
            if (c is >= 'A' and <= 'Z')
                text.Append('-').Append((char)(c + 32));
            else
                text.Append(c);
        return text.ToString();
    }

    // The property name of an attribute, or null for one that is no data-* attribute.
    private static string? NameOf(string attribute)
    {
        if (!attribute.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
            return null;
        var text = new System.Text.StringBuilder();
        for (int i = Prefix.Length; i < attribute.Length; i++)
            if (attribute[i] == '-' && i + 1 < attribute.Length && attribute[i + 1] is >= 'a' and <= 'z')
                text.Append((char)(attribute[++i] - 32));
            else
                text.Append(attribute[i]);
        return text.ToString();
    }

    // -a in a name is no property: its attribute would read back as A.
    private static bool HasDashedLetter(string name)
    {
        for (int i = 0; i + 1 < name.Length; i++)
            if (name[i] == '-' && name[i + 1] is >= 'a' and <= 'z')
                return true;
        return false;
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        DomBindings.TraceTree(tracer, element);
    }

    public override bool TryGetOwnProperty(in PropertyKey key, out PropertyDescriptor descriptor)
    {
        if (!key.IsSymbol && !HasDashedLetter(key.Name) && element.GetAttributeValue(AttributeOf(key.Name)) is { } value)
        {
            descriptor = PropertyDescriptor.Data(value);
            return true;
        }
        return base.TryGetOwnProperty(key, out descriptor);
    }

    public override bool DefineOwnProperty(in PropertyKey key, in PropertyDescriptor descriptor)
    {
        if (key.IsSymbol)
            return base.DefineOwnProperty(key, descriptor);
        string name = key.Name;
        string value = DomBindings.Text(dom.Realm, descriptor.Value);
        if (HasDashedLetter(name))
            throw dom.Realm.DomException(
                "SyntaxError",
                $"Failed to set a named property '{name}' on 'DOMStringMap': '{name}' is not a valid property name."
            );
        if (name.AsSpan().ContainsAny(DomBindings.NotInAttributeNames))
            throw dom.Realm.DomException(
                "InvalidCharacterError",
                $"Failed to set a named property '{name}' on 'DOMStringMap': '{AttributeOf(name)}' is not a valid attribute name."
            );
        DomBindings.SetAttribute(element, AttributeOf(name), value);
        return true;
    }

    public override bool Delete(in PropertyKey key)
    {
        if (key.IsSymbol || HasDashedLetter(key.Name))
            return base.Delete(key);
        DomBindings.RemoveAttribute(element, AttributeOf(key.Name));
        return true;
    }

    public override bool MayHaveIndices => true;

    public override void CollectOwnKeys(List<PropertyKey> keys)
    {
        Heap.Step(element.AttributeCount);
        base.CollectOwnKeys(keys);
        foreach (HtmlAttribute attribute in element.Attributes)
            if (NameOf(attribute.Name) is { } name)
                keys.Add(name);
    }
}
