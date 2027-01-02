using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

// Properties that hold an attribute and change nothing else of a page, and what the document and the navigator tell of features
// that are not there.
internal sealed partial class DomBindings
{
    // WAI-ARIA §10.1: each is its attribute, or null.
    private static readonly string[] AriaNames =
    [
        "Atomic",
        "AutoComplete",
        "BrailleLabel",
        "BrailleRoleDescription",
        "Busy",
        "Checked",
        "ColCount",
        "ColIndex",
        "ColIndexText",
        "ColSpan",
        "Current",
        "Description",
        "Disabled",
        "Expanded",
        "HasPopup",
        "Hidden",
        "Invalid",
        "KeyShortcuts",
        "Label",
        "Level",
        "Live",
        "Modal",
        "MultiLine",
        "MultiSelectable",
        "Orientation",
        "Placeholder",
        "PosInSet",
        "Pressed",
        "ReadOnly",
        "Relevant",
        "Required",
        "RoleDescription",
        "RowCount",
        "RowIndex",
        "RowIndexText",
        "RowSpan",
        "Selected",
        "SetSize",
        "Sort",
        "ValueMax",
        "ValueMin",
        "ValueNow",
        "ValueText",
    ];

    private void AddReflected()
    {
        ReflectNullable(ElementPrototype, "role", "role");
        foreach (string name in AriaNames)
            ReflectNullable(ElementPrototype, $"aria{name}", $"aria-{name.ToLowerInvariant()}");

        JsObject p = HtmlElementPrototype;
        ReflectKeyword(p, "dir", "", null, "ltr", "rtl", "auto");
        Reflect(p, "accessKey");
        ReflectBoolean(p, "autofocus");
        ReflectKeyword(p, "inputMode", "", null, "none", "text", "tel", "url", "email", "numeric", "decimal", "search");
        ReflectKeyword(p, "enterKeyHint", "", null, "enter", "done", "go", "next", "previous", "search", "send");
        Getter(
            p,
            "autocapitalize",
            static (_, self, _) =>
                ElementThis(self).GetAttributeValue("autocapitalize")?.ToLowerInvariant() switch
                {
                    null or "" => "",
                    "off" or "none" => "none",
                    ("words" or "characters") and var known => known,
                    _ => "sentences",
                },
            static (realm, self, arguments) =>
            {
                SetAttribute(ElementThis(self), "autocapitalize", Text(realm, Argument(arguments, 0)));
                return JsValue.Undefined;
            }
        );
        Switch(p, "draggable", "true", "false", static element => element.LocalName == "img" || IsLink(element));
        Switch(p, "spellcheck", "true", "false", static element => IsSwitchedOn(element, "spellcheck", "true", "false"));
        Switch(p, "translate", "yes", "no", static element => IsSwitchedOn(element, "translate", "yes", "no"));
        AddNonce(p);

        p = _elementPrototypes["img"];
        foreach (string name in new[] { "name", "useMap" })
            Reflect(p, name);
        ReflectBoolean(p, "isMap");
        ReflectReferrerPolicy(p);
        ReflectCrossOrigin(p);
        ReflectFetchPriority(p);
        AddDecoding(p);
        ReflectCrossOrigin((JsObject)_elementPrototypes["video"].Prototype!);

        p = _elementPrototypes["a"];
        foreach (string name in new[] { "name", "hreflang", "type", "ping", "coords", "shape", "charset", "rev" })
            Reflect(p, name);
        ReflectReferrerPolicy(p);

        p = _elementPrototypes["input"];
        Address(p, "src");
        foreach (string name in new[] { "align", "dirName", "useMap" })
            Reflect(p, name);
        ReflectBoolean(p, "webkitdirectory");
        ImageSide(p, "width", static size => size.Width);
        ImageSide(p, "height", static size => size.Height);
        Getter(p, "list", static (realm, self, _) => Of(realm).Wrap(SuggestionsOf(ElementThis(self))));

        p = _elementPrototypes["form"];
        ReflectKeyword(p, "autocomplete", "on", null, "on", "off");
        Reflect(p, "rel");
        AddRelList(p);

        p = _elementPrototypes["script"];
        Reflect(p, "event");
        Reflect(p, "htmlFor", "for");
    }

    private static bool IsLink(HtmlElement element) => element.LocalName == "a" && element.HasAttribute("href");

    // An attribute that a script reads as null where there is none, and takes away by setting null or undefined.
    private void ReflectNullable(JsObject p, string name, string attribute) =>
        Getter(
            p,
            name,
            (_, self, _) => ElementThis(self).GetAttributeValue(attribute) is { } value ? value : JsValue.Null,
            (realm, self, arguments) =>
            {
                HtmlElement element = ElementThis(self);
                if (Argument(arguments, 0) is { IsNull: false, IsUndefined: false } value)
                    SetAttribute(element, attribute, Text(realm, value));
                else
                    RemoveAttribute(element, attribute);
                return JsValue.Undefined;
            }
        );

    // An attribute of which a script reads only the words it can hold, in lower case (HTML §2.6.1).
    private void ReflectKeyword(JsObject p, string name, string invalid, string? missing, params string[] words)
    {
        string key = name.ToLowerInvariant();
        Getter(
            p,
            name,
            (_, self, _) =>
            {
                if (ElementThis(self).GetAttributeValue(key) is not { } value)
                    return missing ?? invalid;
                int index = Array.FindIndex(words, word => word.Equals(value, StringComparison.OrdinalIgnoreCase));
                return index < 0 ? invalid : words[index];
            },
            (realm, self, arguments) =>
            {
                SetAttribute(ElementThis(self), key, Text(realm, Argument(arguments, 0)));
                return JsValue.Undefined;
            }
        );
    }

    // A property that is true or false and an attribute with a word for each.
    private void Switch(JsObject p, string name, string on, string off, Func<HtmlElement, bool> otherwise) =>
        Getter(
            p,
            name,
            (_, self, _) =>
            {
                HtmlElement element = ElementThis(self);
                string? value = element.GetAttributeValue(name);
                return on.Equals(value, StringComparison.OrdinalIgnoreCase)
                    || !off.Equals(value, StringComparison.OrdinalIgnoreCase) && otherwise(element);
            },
            (_, self, arguments) =>
            {
                SetAttribute(ElementThis(self), name, Operations.ToBoolean(Argument(arguments, 0)) ? on : off);
                return JsValue.Undefined;
            }
        );

    // The nearest element that says it decides; without one it is on.
    private static bool IsSwitchedOn(HtmlElement element, string name, string on, string off)
    {
        for (HtmlElement? at = element; at is not null; at = at.ParentNode as HtmlElement)
        {
            Heap.Step();
            string? value = at.GetAttributeValue(name);
            if (value is "" || on.Equals(value, StringComparison.OrdinalIgnoreCase))
                return true;
            if (off.Equals(value, StringComparison.OrdinalIgnoreCase))
                return false;
        }
        return true;
    }

    /// <summary>Gets the nonce that a script gave an element; null where none did, or the attribute changed since.</summary>
    internal string? NonceSetOf(HtmlElement element) =>
        WrapperOf(element)?.Nonce is { } own && own.Beside == element.GetAttributeValue("nonce") ? own.Value : null;

    // HTML §2.5.6: where a header brought the page a policy, the nonce of an element that comes into the page goes out of its
    // attribute, where a style sheet could read it.
    private void HideNonce(HtmlElement element)
    {
        if (Page.Identity.Guard?.HidesNonces != true || element.GetAttributeValue("nonce") is not { Length: > 0 } nonce)
            return;
        nonce = NonceSetOf(element) ?? nonce;
        element.SetAttribute("nonce", "");
        KeepNonce(element, nonce);
    }

    private void KeepNonce(HtmlElement element, string nonce)
    {
        Heap.Allocate(Heap.ObjectBytes);
        This(Wrap(element)).Nonce = new(nonce, element.GetAttributeValue("nonce"));
        _hasNonces = true;
    }

    // Whether an element has one beside its attribute, which its copies have too.
    private bool _hasNonces;

    private string? NonceBeside(HtmlElement element) => NonceSetOf(element) ?? Page.Identity.Guard?.HiddenNonceOf(element);

    private void CopyNonces(HtmlNode from, HtmlNode to)
    {
        if (!_hasNonces && Page.Identity.Guard?.HidesNonces != true)
            return;
        foreach ((HtmlNode old, HtmlNode made) in Walk(from).Prepend(from).Zip(Walk(to).Prepend(to)))
            if (old is HtmlElement element && NonceBeside(element) is { } nonce)
                KeepNonce((HtmlElement)made, nonce);
    }

    // HTML §2.5.6: a nonce that a script sets is kept beside the attribute, which goes first again once it changes.
    private void AddNonce(JsObject p) =>
        Getter(
            p,
            "nonce",
            static (_, self, _) =>
            {
                DomNode node = ElementWrapper(self);
                var element = (HtmlElement)node.Node;
                return node.Dom.NonceBeside(element) ?? element.GetAttributeValue("nonce") ?? "";
            },
            static (realm, self, arguments) =>
            {
                DomNode node = ElementWrapper(self);
                string value = Text(realm, Argument(arguments, 0));
                node.Dom.KeepNonce((HtmlElement)node.Node, value);
                return JsValue.Undefined;
            }
        );

    // HTML §4.10.5.3.9: the datalist an input names, for the types that suggest.
    private static HtmlElement? SuggestionsOf(HtmlElement input)
    {
        if (
            input.GetAttributeValue("list") is not { Length: > 0 } id
            || InputType(input)
                is "hidden"
                    or "checkbox"
                    or "radio"
                    or "file"
                    or "password"
                    or "submit"
                    or "image"
                    or "reset"
                    or "button"
        )
            return null;
        HtmlNode root = input;
        while (root.ParentNode is { } parent)
        {
            Heap.Step();
            root = parent;
        }
        HtmlElement? named = Elements(root).FirstOrDefault(element => element.GetAttributeValue("id") == id);
        return named is { LocalName: "datalist" } ? named : null;
    }

    // decode: settled when the image was read. Nothing is decoded for it, which comes when the image is drawn.
    private void AddDecoding(JsObject images) =>
        Method(
            images,
            "decode",
            0,
            static (realm, self, _) =>
            {
                DomNode node = ElementWrapper(self);
                var element = (HtmlElement)node.Node;
                DomBindings dom = Of(realm);
                var promise = new JsPromise(realm.PromisePrototype);
                if (dom.Page.Images.IsComplete(element))
                    dom.Decoded(promise, dom.Page.Images.SizeOf(element) is not null);
                else
                {
                    Heap.Allocate(Heap.ObjectBytes);
                    (node.Decoding ??= []).Add((dom.Page.Images.SourceOf(element), promise));
                }
                return promise.AsValue();
            }
        );

    private void Decoded(JsPromise promise, bool isRead)
    {
        if (isRead)
            Realm.ResolvePromise(promise, JsValue.Undefined);
        else
            Realm.RejectPromise(
                promise,
                Realm.Materialize(Realm.DomException("EncodingError", "The source image cannot be decoded."))
            );
    }

    // An image was read or failed, or was given another source since: whoever waits for it hears of that.
    private void SettleDecoding(HtmlNode? target, bool isLoad, bool isLatest)
    {
        if (target?.RuntimeData is not DomNode { Decoding: { Count: > 0 } waiting } node)
            return;
        string? source = Page.Images.SourceOf((HtmlElement)target);
        List<(JsPromise Promise, bool IsRead)> settled = [];
        waiting.RemoveAll(item =>
        {
            if (item.Source == source && !isLatest)
                return false;
            settled.Add((item.Promise, isLoad && item.Source == source));
            return true;
        });
        if (waiting.Count == 0)
            node.Decoding = null;
        RunTask(() =>
        {
            foreach ((JsPromise promise, bool isRead) in settled)
                Decoded(promise, isRead);
        });
    }

    private void AddAbsentFeatures(JsObject p)
    {
        foreach (string name in new[] { "prerendering", "wasDiscarded", "fullscreenEnabled" })
            Getter(p, name, static (_, _, _) => false);
        Getter(p, "fullscreenElement", static (_, _, _) => JsValue.Null);
        foreach (
            string name in new[] { "queryCommandSupported", "queryCommandEnabled", "queryCommandState", "queryCommandIndeterm" }
        )
            Method(
                p,
                name,
                1,
                (realm, _, arguments) =>
                {
                    RequireArguments(arguments, 1, name, "Document");
                    // execCommand has this one alone.
                    if (!Text(realm, arguments[0]).Equals("copy", StringComparison.OrdinalIgnoreCase))
                        return false;
                    IScriptPage page = Of(realm).Page;
                    return name switch
                    {
                        "queryCommandSupported" => true,
                        "queryCommandEnabled" => page.HasActivation && page.SelectedText().Length > 0,
                        _ => false,
                    };
                }
            );
        Method(
            p,
            "queryCommandValue",
            1,
            static (_, _, arguments) =>
            {
                RequireArguments(arguments, 1, "queryCommandValue", "Document");
                return "";
            }
        );
        Getter(
            p,
            "dir",
            static (_, self, _) =>
                DocumentThis(self).DocumentElement?.GetAttributeValue("dir")?.ToLowerInvariant()
                    is ("ltr" or "rtl" or "auto")
                        and var dir
                    ? dir
                    : "",
            static (realm, self, arguments) =>
            {
                string dir = Text(realm, Argument(arguments, 0));
                if (DocumentThis(self).DocumentElement is { } root)
                    SetAttribute(root, "dir", dir);
                return JsValue.Undefined;
            }
        );
        // Nothing here knows when the file was changed: it is now then (HTML §3.1.3).
        Getter(
            p,
            "lastModified",
            static (realm, _, _) =>
                TimeZoneInfo
                    .ConvertTime(realm.WallClock(), realm.TimeZone)
                    .ToString("MM/dd/yyyy HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)
        );
        DocumentList(
            "anchors",
            static e => e is { LocalName: "a", IsSvg: false } && e.HasAttribute("name"),
            static dom => dom._changes
        );
        DocumentList("embeds", static e => e.LocalName == "embed", static dom => dom.ElementVersion);
        Getter(p, "plugins", static (_, self, _) => self.ObjectOrNull!.Get("embeds"));
        DocumentList("applets", static _ => false, static _ => 0);
        AddFonts(p);
        AddAnimations(ElementPrototype, p);
    }

    // HTML §8.10.1.1 has every browser say the first four, and §8.10.1.6 an empty list of one that shows no PDF files.
    private void AddNavigatorFacts(JsObject p)
    {
        foreach (
            (string name, JsValue value) in new (string, JsValue)[]
            {
                ("appCodeName", "Mozilla"),
                ("appName", "Netscape"),
                ("product", "Gecko"),
                ("productSub", "20030107"),
                ("vendorSub", ""),
                ("webdriver", false),
                ("pdfViewerEnabled", false),
                ("doNotTrack", JsValue.Null),
                // The same for everybody: how many the machine has is nobody's business.
                ("hardwareConcurrency", 4),
            }
        )
            Getter(p, name, (_, _, _) => value);
        Getter(
            p,
            "appVersion",
            static (realm, _, _) =>
                Of(realm).Page.UserAgent is var agent && agent.StartsWith("Mozilla/", StringComparison.Ordinal)
                    ? agent["Mozilla/".Length..]
                    : agent
        );
        Method(p, "javaEnabled", 0, static (_, _, _) => false);
        foreach (
            (string member, string list, string item) in new[]
            {
                ("plugins", "PluginArray", "Plugin"),
                ("mimeTypes", "MimeTypeArray", "MimeType"),
            }
        )
        {
            Interface(item, new JsObject(Realm.ObjectPrototype), null, null);
            var prototype = new JsObject(Realm.ObjectPrototype);
            Interface(list, prototype, null, null);
            Getter(prototype, "length", static (_, _, _) => 0);
            foreach (string name in new[] { "item", "namedItem" })
                Method(
                    prototype,
                    name,
                    1,
                    (_, _, arguments) =>
                    {
                        RequireArguments(arguments, 1, name, list);
                        return JsValue.Null;
                    }
                );
            if (member == "plugins")
                Method(prototype, "refresh", 0, static (_, _, _) => JsValue.Undefined);
            prototype.Add(Realm.SymbolIterator, Realm.ArrayValues, PropertyFlags.Hidden);
            var empty = new JsObject(prototype);
            Getter(p, member, Always(empty));
        }
        var activationPrototype = new JsObject(Realm.ObjectPrototype);
        Interface("UserActivation", activationPrototype, null, null);
        Getter(activationPrototype, "isActive", static (realm, _, _) => Of(realm).Page.HasActivation);
        Getter(activationPrototype, "hasBeenActive", static (realm, _, _) => Of(realm).Page.HasBeenActive);
        var activation = new JsObject(activationPrototype);
        Getter(p, "userActivation", Always(activation));
    }

    private void AddOrientation(JsObject screens)
    {
        var p = new JsObject(EventTargetPrototype);
        Interface("ScreenOrientation", p, (JsObject)EventTargetPrototype.Get("constructor").ObjectOrNull!, null);
        Getter(
            p,
            "type",
            static (realm, _, _) =>
                Of(realm).Page.Media is var media && media.ViewportWidth < media.ViewportHeight
                    ? "portrait-primary"
                    : "landscape-primary"
        );
        Getter(p, "angle", static (_, _, _) => 0);
        AddHandler(p, "change");
        var orientation = new ListenerTarget(p);
        Getter(screens, "orientation", Always(orientation));
    }
}
