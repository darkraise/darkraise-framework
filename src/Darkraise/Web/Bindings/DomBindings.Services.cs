using System.Text;
using Darkraise.Css;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

// The window's services: getComputedStyle, storage, the clipboard, alert, and location's setters. Leaving the page and
// writing the clipboard need user activation (the page keeps it), and a script waits in alert until the user closes it.
internal sealed partial class DomBindings
{
    private JsObject _stylePrototype = null!;

    // The names of Storage's members and Object's, as they were made: no item is a property under one of them.
    public HashSet<string> StorageMembers { get; } = new(StringComparer.Ordinal);

    private void AddServices()
    {
        AddInertDocuments();
        AddWriting();
        AddStyle();
        AddStorage();
        AddClipboard();
        AddBase64();
        AddUrl();
        AddFiles();
        AddImageData();
        AddTrustedTypes();
        AddFormData();
        AddAbort();
        AddMessages();
        AddBroadcast();
        AddNotices();
        AddEncoding();
        AddStreams();
        AddRequests();
        JsObject global = Realm.GlobalObject;
        Method(
            global,
            "alert",
            0,
            static (realm, _, arguments) =>
            {
                Of(realm).Page.Alert(arguments.Length == 0 ? "" : Text(realm, arguments[0]));
                return JsValue.Undefined;
            }
        );
        Method(
            global,
            "getComputedStyle",
            1,
            static (realm, _, arguments) =>
            {
                RequireArguments(arguments, 1, "getComputedStyle", "Window");
                if ((arguments[0].ObjectOrNull as DomNode)?.Node is not HtmlElement element)
                    throw JsException.Type(
                        "Failed to execute 'getComputedStyle' on 'Window': parameter 1 is not of type 'Element'."
                    );
                JsValue argument = Argument(arguments, 1);
                string? pseudo = argument.IsNull || argument.IsUndefined ? null : Text(realm, argument);
                ChargeCss(pseudo ?? "");
                // Only the name of a highlight depends on the case of its letters.
                bool isHighlight = pseudo is not null && StyleEngine.NameIn(pseudo) is not null;
                if (!isHighlight)
                    pseudo = pseudo?.ToLowerInvariant();
                if (
                    !isHighlight
                    && pseudo
                        is not (
                            "::before"
                            or ":before"
                            or "::after"
                            or ":after"
                            or "::marker"
                            or "::placeholder"
                            or "::selection"
                            or "::file-selector-button"
                            or "::first-letter"
                            or ":first-letter"
                            or "::backdrop"
                        )
                )
                    pseudo = null;
                DomBindings dom = Of(realm).HomeOf(element);
                return new DomComputedStyle(dom._stylePrototype, dom, element, pseudo).AsValue();
            }
        );
    }

    // Text of bytes, a character each, as base64 and back.

    private void AddBase64()
    {
        Method(
            Realm.GlobalObject,
            "btoa",
            1,
            static (realm, _, arguments) =>
            {
                RequireArguments(arguments, 1, "btoa", "Window");
                string text = Text(realm, arguments[0]);
                Heap.Allocate(Heap.HeaderBytes + text.Length + Heap.StringBytes((text.Length + 2L) / 3 * 4));
                var bytes = new byte[text.Length];
                for (int i = 0; i < bytes.Length; i++)
                {
                    Heap.Pace(i);
                    if (text[i] > 0xFF)
                        throw Of(realm)
                            .Error(
                                "InvalidCharacterError",
                                "btoa",
                                "Window",
                                "The string to be encoded contains characters outside of the Latin1 range."
                            );
                    bytes[i] = (byte)text[i];
                }
                return Convert.ToBase64String(bytes);
            }
        );
        Method(
            Realm.GlobalObject,
            "atob",
            1,
            static (realm, _, arguments) =>
            {
                RequireArguments(arguments, 1, "atob", "Window");
                string text = Text(realm, arguments[0]);
                Heap.Allocate(3 * Heap.StringBytes(text.Length));
                return Decode(text)
                    ?? throw Of(realm)
                        .Error("InvalidCharacterError", "atob", "Window", "The string to be decoded is not correctly encoded.");
            }
        );
    }

    // The standard's forgiving decode: white space is skipped, and the padding may be missing.
    private static string? Decode(string text)
    {
        var digits = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            Heap.Pace(i);
            if (text[i] is not (' ' or '\t' or '\n' or '\f' or '\r'))
                digits.Append(text[i]);
        }
        if (digits.Length % 4 == 0 && digits.Length > 0 && digits[^1] == '=')
            digits.Length -= digits[^2] == '=' ? 2 : 1;
        if (digits.Length % 4 == 1)
            return null;
        string encoded = digits.ToString();
        var decoded = new StringBuilder(encoded.Length / 4 * 3 + 2);
        int bits = 0;
        for (int i = 0; i < encoded.Length; i++)
        {
            Heap.Pace(i);
            int value = encoded[i] switch
            {
                >= 'A' and <= 'Z' and var c => c - 'A',
                >= 'a' and <= 'z' and var c => c - 'a' + 26,
                >= '0' and <= '9' and var c => c - '0' + 52,
                '+' => 62,
                '/' => 63,
                _ => -1,
            };
            if (value < 0)
                return null;
            bits = (bits << 6 | value) & 0xFFFFFF;
            // Four digits hold three bytes: each but the first completes one.
            if (i % 4 != 0)
                decoded.Append((char)(bits >> (6 - 2 * (i % 4)) & 0xFF));
        }
        return decoded.ToString();
    }

    // CSSStyleDeclaration.

    private void AddStyle()
    {
        JsObject p = _stylePrototype = new JsObject(Realm.ObjectPrototype);
        Interface("CSSStyleDeclaration", p, null, null);
        Getter(
            p,
            "cssText",
            static (_, self, _) => StyleThis(self).CssText,
            static (realm, self, arguments) =>
            {
                StyleThis(self).CssText = Text(realm, Argument(arguments, 0));
                return JsValue.Undefined;
            }
        );
        p.Add(Realm.SymbolIterator, Realm.ArrayValues, PropertyFlags.Hidden);
        Getter(p, "length", static (_, self, _) => StyleThis(self).Length);
        Getter(p, "parentRule", static (_, self, _) => StyleThis(self).ParentRule);
        Method(p, "item", 1, static (realm, self, arguments) => StyleThis(self).ItemAt(Position(realm, arguments, 0)));
        Method(
            p,
            "getPropertyValue",
            1,
            static (realm, self, arguments) =>
            {
                DomStyleObject style = StyleThis(self);
                RequireArguments(arguments, 1, "getPropertyValue", "CSSStyleDeclaration");
                string value = style.Get(CssName(Text(realm, arguments[0])));
                Heap.Allocate(Heap.StringBytes(value.Length));
                return value;
            }
        );
        Method(
            p,
            "getPropertyPriority",
            1,
            static (realm, self, arguments) =>
            {
                DomStyleObject style = StyleThis(self);
                RequireArguments(arguments, 1, "getPropertyPriority", "CSSStyleDeclaration");
                return style.IsImportant(CssName(Text(realm, arguments[0]))) ? "important" : "";
            }
        );
        Method(
            p,
            "setProperty",
            2,
            static (realm, self, arguments) =>
            {
                DomStyleObject style = StyleThis(self);
                RequireArguments(arguments, 2, "setProperty", "CSSStyleDeclaration");
                string name = CssName(Text(realm, arguments[0]));
                string value = arguments[1].IsNull ? "" : Text(realm, arguments[1]);
                JsValue given = Argument(arguments, 2);
                string priority = given.IsUndefined || given.IsNull ? "" : Text(realm, given);
                bool important = priority.Equals("important", StringComparison.OrdinalIgnoreCase);
                if (important || priority.Length == 0)
                    style.Set(name, value, important);
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "removeProperty",
            1,
            static (realm, self, arguments) =>
            {
                DomStyleObject style = StyleThis(self);
                RequireArguments(arguments, 1, "removeProperty", "CSSStyleDeclaration");
                string name = CssName(Text(realm, arguments[0]));
                string old = style.Get(name);
                style.Set(name, "", important: false);
                return old;
            }
        );
    }

    private static string CssName(string name) =>
        name.StartsWith("--", StringComparison.Ordinal) ? name : name.ToLowerInvariant();

    private DomStyle StyleOf(DomNode wrapper) =>
        wrapper.Style ??= new DomStyle(_stylePrototype, this, new AttributeHome((HtmlElement)wrapper.Node, Page.Identity.Guard));

    private static DomStyleObject StyleThis(JsValue self) =>
        self.ObjectOrNull as DomStyleObject ?? throw JsException.Type("Illegal invocation");

    private void AddStorage()
    {
        var p = new JsObject(Realm.ObjectPrototype);
        Interface("Storage", p, null, null);
        Getter(p, "length", static (_, self, _) => StorageThis(self).Area.Count);
        Method(
            p,
            "key",
            1,
            static (realm, self, arguments) =>
            {
                StorageArea area = StorageThis(self).Area;
                RequireArguments(arguments, 1, "key", "Storage");
                double index = Operations.ToIntegerOrInfinity(Operations.ToNumber(realm, arguments[0]));
                return index >= 0 && index < area.Count ? area.KeyAt((int)index) : JsValue.Null;
            }
        );
        Method(
            p,
            "getItem",
            1,
            static (realm, self, arguments) =>
            {
                StorageArea area = StorageThis(self).Area;
                RequireArguments(arguments, 1, "getItem", "Storage");
                return area.Get(Text(realm, arguments[0])) is { } value ? value : JsValue.Null;
            }
        );
        Method(
            p,
            "setItem",
            2,
            static (realm, self, arguments) =>
            {
                DomStorage storage = StorageThis(self);
                RequireArguments(arguments, 2, "setItem", "Storage");
                string key = Text(realm, arguments[0]);
                storage.SetItem(realm, key, Text(realm, arguments[1]), $"Failed to execute 'setItem' on 'Storage'");
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "removeItem",
            1,
            static (realm, self, arguments) =>
            {
                StorageArea area = StorageThis(self).Area;
                RequireArguments(arguments, 1, "removeItem", "Storage");
                Heap.Step(area.Count);
                area.Remove(Text(realm, arguments[0]), Of(realm).Page);
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "clear",
            0,
            static (realm, self, _) =>
            {
                StorageThis(self).Area.Clear(Of(realm).Page);
                return JsValue.Undefined;
            }
        );
        var members = new List<PropertyKey>();
        p.CollectOwnKeys(members);
        Realm.ObjectPrototype.CollectOwnKeys(members);
        foreach (PropertyKey member in members)
            if (!member.IsSymbol)
                StorageMembers.Add(member.Name);
        AddStorages(p);
        AddIndexedDb();
    }

    private static DomStorage StorageThis(JsValue self) =>
        self.ObjectOrNull as DomStorage ?? throw JsException.Type("Illegal invocation");

    // The clipboard: navigator.clipboard.writeText, and execCommand('copy') for older pages.

    private void AddClipboard()
    {
        var clipboardPrototype = new JsObject(Realm.ObjectPrototype);
        Interface("Clipboard", clipboardPrototype, null, null);
        var clipboard = new JsObject(clipboardPrototype);
        Method(
            clipboardPrototype,
            "writeText",
            1,
            static (realm, _, arguments) =>
            {
                DomBindings dom = Of(realm);
                var promise = new JsPromise(realm.PromisePrototype);
                JsException? refused =
                    arguments.Length == 0
                        ? JsException.Type(
                            "Failed to execute 'writeText' on 'Clipboard': 1 argument required, but only 0 present."
                        )
                    : !dom.Page.HasActivation
                        ? realm.DomException(
                            "NotAllowedError",
                            "Failed to execute 'writeText' on 'Clipboard': Write permission denied: no click or key press led to it."
                        )
                    : !dom.Page.CopyText(Text(realm, arguments[0]))
                        ? realm.DomException(
                            "NotAllowedError",
                            "Failed to execute 'writeText' on 'Clipboard': Write permission denied."
                        )
                    : null;
                if (refused is null)
                    realm.ResolvePromise(promise, JsValue.Undefined);
                else
                    realm.RejectPromise(promise, realm.Materialize(refused));
                return promise.AsValue();
            }
        );
        var navigatorPrototype = new JsObject(Realm.ObjectPrototype);
        Interface("Navigator", navigatorPrototype, null, null);
        var navigator = new JsObject(navigatorPrototype);
        if (Page.IsSecure)
            Getter(navigatorPrototype, "clipboard", Always(clipboard));
        Getter(
            navigatorPrototype,
            "cookieEnabled",
            static (realm, _, _) => Of(realm).Page is { Identity.IsWeb: true, HasOpaqueOrigin: false }
        );
        Getter(navigatorPrototype, "language", static (_, _, _) => "en-US");
        var languages = new JsArray(Realm.ArrayPrototype, ["en-US"]);
        languages.Restrict(freeze: true);
        Getter(navigatorPrototype, "languages", Always(languages));
        Getter(navigatorPrototype, "maxTouchPoints", static (_, _, _) => 0);
        Getter(navigatorPrototype, "vendor", static (_, _, _) => "");
        Getter(navigatorPrototype, "onLine", static (realm, _, _) => Of(realm).Page.Identity.HasNetwork);
        Getter(navigatorPrototype, "platform", static (_, _, _) => "");
        AddNavigatorFacts(navigatorPrototype);
        Getter(navigatorPrototype, "userAgent", static (realm, _, _) => Of(realm).Page.UserAgent);
        Realm.GlobalObject.Add("navigator", navigator.AsValue(), PropertyFlags.Default);

        // Other commands edit the page, which nothing here can: they answer false, as for an unsupported one.
        Method(
            DocumentPrototype,
            "execCommand",
            1,
            static (realm, self, arguments) =>
            {
                DocumentThis(self);
                RequireArguments(arguments, 1, "execCommand", "Document");
                DomBindings dom = Of(realm);
                if (!Text(realm, arguments[0]).Equals("copy", StringComparison.OrdinalIgnoreCase) || !dom.Page.HasActivation)
                    return false;
                string text = dom.Page.SelectedText();
                Heap.Allocate(Heap.StringBytes(text.Length));
                return text.Length > 0 && dom.Page.CopyText(text);
            }
        );
    }

    // location's hash as the address keeps it: what a URL cannot hold is percent-encoded (URL §1.3's fragment set).
    private static string Fragment(string text)
    {
        if (text.StartsWith('#'))
            text = text[1..];
        Heap.Allocate(6L * text.Length);
        Heap.StepText(text.Length);
        var encoded = new StringBuilder(text.Length);
        Span<byte> utf8 = stackalloc byte[4];
        foreach (Rune rune in text.EnumerateRunes())
        {
            if (rune.Value is '\t' or '\n' or '\r')
                continue;
            if (rune.Value is > 0x20 and < 0x7F and not ('"' or '<' or '>' or '`'))
            {
                encoded.Append((char)rune.Value);
                continue;
            }
            foreach (byte b in utf8[..rune.EncodeToUtf8(utf8)])
                encoded.Append('%').Append(b.ToString("X2", System.Globalization.CultureInfo.InvariantCulture));
        }
        return encoded.ToString();
    }
}

/// <summary>A page's storage as a script sees it: its items are properties too, unless Storage has a member of the name.</summary>
internal sealed class DomStorage(JsObject prototype, DomBindings dom, bool isSession) : JsObject(prototype)
{
    // Null until a script uses it: only then is it read from where it is kept.
    private StorageArea? _used;

    public StorageArea Area => _used = dom.Page.StorageOf(isSession)!;

    public void SetItem(Realm realm, string key, string value, string failed)
    {
        if (!Area.Set(key, value, dom.Page))
            throw realm.DomException(
                "QuotaExceededError",
                $"{failed}: Setting the value of '{RuntimeIssues.Cut(key)}' exceeded the quota."
            );
    }

    // Not looked up on a prototype: a script can change them all, and make Storage.prototype inherit from this object.
    private bool IsItem(in PropertyKey key) => !key.IsSymbol && !dom.StorageMembers.Contains(key.Name);

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        if (_used is { } area)
            tracer.Add(area.Bytes + (long)area.Count * Heap.ObjectBytes);
    }

    public override bool MayHaveIndices => true;

    public override bool TryGetOwnProperty(in PropertyKey key, out PropertyDescriptor descriptor)
    {
        if (IsItem(key) && Area.Get(key.Name) is { } value)
        {
            descriptor = PropertyDescriptor.Data(value);
            return true;
        }
        return base.TryGetOwnProperty(key, out descriptor);
    }

    public override bool DefineOwnProperty(in PropertyKey key, in PropertyDescriptor descriptor)
    {
        if (!IsItem(key))
            return base.DefineOwnProperty(key, descriptor);
        string value = DomBindings.Text(dom.Realm, descriptor.Value);
        SetItem(dom.Realm, key.Name, value, $"Failed to set the '{RuntimeIssues.Cut(key.Name)}' property on 'Storage'");
        return true;
    }

    public override bool Delete(in PropertyKey key)
    {
        if (!IsItem(key))
            return base.Delete(key);
        Heap.Step(Area.Count);
        Area.Remove(key.Name, dom.Page);
        return true;
    }

    public override void CollectOwnKeys(List<PropertyKey> keys)
    {
        Heap.Step(Area.Count);
        base.CollectOwnKeys(keys);
        foreach (string key in Area.Keys)
            if (IsItem(key))
                keys.Add(key);
    }
}
