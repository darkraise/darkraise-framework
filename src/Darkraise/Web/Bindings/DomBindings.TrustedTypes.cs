using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

// Trusted Types §2: texts that a policy of the page made, for the places where a text becomes markup, code or a script's address.
internal sealed partial class DomBindings
{
    private static readonly string[] TrustedKinds = ["HTML", "Script", "ScriptURL"];

    private const string XlinkHref = "xlink:href";

    private readonly HashSet<string> _trustedNames = new(StringComparer.Ordinal);
    private readonly JsObject[] _trustedPrototypes = new JsObject[3];
    private JsObject _trustedPolicyPrototype = null!;
    private DomTrustedPolicy? _defaultTrustedPolicy;

    private void AddTrustedTypes()
    {
        for (int i = 0; i < TrustedKinds.Length; i++)
        {
            string type = "Trusted" + TrustedKinds[i];
            var kindOf = (TrustedKind)i;
            JsObject p = _trustedPrototypes[i] = new JsObject(Realm.ObjectPrototype);
            Interface(type, p, null, null);
            foreach (string name in new[] { "toString", "toJSON" })
                Method(p, name, 0, (_, self, _) => TrustedText(self, kindOf));
        }

        JsObject policy = _trustedPolicyPrototype = new JsObject(Realm.ObjectPrototype);
        Interface("TrustedTypePolicy", policy, null, null);
        Getter(policy, "name", static (_, self, _) => Receiver<DomTrustedPolicy>(self).Name);
        for (int i = 0; i < TrustedKinds.Length; i++)
        {
            var kind = (TrustedKind)i;
            string name = "create" + TrustedKinds[i];
            Method(
                policy,
                name,
                1,
                (realm, self, arguments) =>
                {
                    RequireArguments(arguments, 1, name, "TrustedTypePolicy");
                    return Of(realm).Trust(Receiver<DomTrustedPolicy>(self), kind, arguments).AsValue();
                }
            );
        }

        JsObject factory = new(Realm.ObjectPrototype);
        Interface("TrustedTypePolicyFactory", factory, null, null);
        Method(factory, "createPolicy", 1, static (realm, _, arguments) => Of(realm).NewTrustedPolicy(arguments).AsValue());
        for (int i = 0; i < TrustedKinds.Length; i++)
        {
            var kind = (TrustedKind)i;
            string name = "is" + TrustedKinds[i];
            Method(
                factory,
                name,
                1,
                (_, _, arguments) =>
                {
                    RequireArguments(arguments, 1, name, "TrustedTypePolicyFactory");
                    return TrustedTextOf(arguments[0], kind) is not null;
                }
            );
        }
        Getter(factory, "emptyHTML", Always(new DomTrustedText(_trustedPrototypes[0], TrustedKind.Html, "")));
        Getter(factory, "emptyScript", Always(new JsTrustedCode(_trustedPrototypes[1], "")));
        Getter(factory, "defaultPolicy", static (realm, _, _) => Of(realm)._defaultTrustedPolicy?.AsValue() ?? JsValue.Null);
        foreach (string asked in new[] { "getAttributeType", "getPropertyType" })
            Method(
                factory,
                asked,
                2,
                (realm, _, arguments) =>
                {
                    RequireArguments(arguments, 2, asked, "TrustedTypePolicyFactory");
                    string element = Text(realm, arguments[0]).ToLowerInvariant();
                    string member = Text(realm, arguments[1]);
                    TrustedKind? kind =
                        asked == "getPropertyType"
                            ? KindOfProperty(element, member)
                            : KindOfAttribute(element, member.ToLowerInvariant());
                    return kind is { } known ? "Trusted" + TrustedKinds[(int)known] : JsValue.Null;
                }
            );
        Getter(Realm.GlobalObject, "trustedTypes", Always(new JsObject(factory)));
    }

    private static TrustedKind? KindOfAttribute(string element, string name) =>
        (element, name) switch
        {
            ("iframe", "srcdoc") => TrustedKind.Html,
            ("script" or "embed", "src") or ("object", "data" or "codebase") => TrustedKind.ScriptUrl,
            _ => name.StartsWith("on", StringComparison.Ordinal) && HandlerEvents.Contains(name[2..]) ? TrustedKind.Script : null,
        };

    private static TrustedKind? KindOfProperty(string element, string name) =>
        (element, name) switch
        {
            (_, "innerHTML" or "outerHTML") or ("iframe", "srcdoc") => TrustedKind.Html,
            ("script", "text" or "textContent" or "innerText") => TrustedKind.Script,
            ("script" or "embed", "src") or ("object", "data" or "codeBase") => TrustedKind.ScriptUrl,
            _ => null,
        };

    // Gets the text to take for one that becomes markup, code or a script's address (Trusted Types §3.5): of the kind that the
    // place asks for, or any where no policy of the page asks for trusted ones, or what the page's default policy makes of it.
    private static string Checked(
        Realm realm,
        JsValue given,
        TrustedKind kind,
        string type,
        string member,
        bool isMethod = false,
        string? sink = null
    )
    {
        if (TrustedTextOf(given, kind) is { } trusted)
            return trusted;
        string text = Text(realm, given);
        DomBindings dom = Of(realm);
        if (!dom.Page.WatchesTrustedTypes)
            return text;
        string name = TrustedKinds[(int)kind];
        sink ??= $"{type} {member}";
        string reason = "";
        if (dom._defaultTrustedPolicy is { } policy)
        {
            if (policy.Makers[(int)kind] is { } maker)
            {
                JsValue made = maker.Call(JsValue.Undefined, [text, "Trusted" + name, sink]);
                if (!made.IsNullish)
                    return Text(realm, made);
            }
            reason = " and the 'default' policy failed to execute";
        }
        if (!dom.Page.RefusesText(sink, text))
            return text;
        string failed = isMethod
            ? $"Failed to execute '{member}' on '{type}'"
            : $"Failed to set the '{member}' property on '{type}'";
        throw JsException.Type($"{failed}: This document requires 'Trusted{name}' assignment{reason}.");
    }

    // The same for the value of an attribute, whose name is in small letters.
    internal static string CheckedAttribute(
        Realm realm,
        HtmlElement element,
        string name,
        JsValue given,
        string type,
        string member,
        bool isMethod = false
    )
    {
        TrustedKind? kind = element.IsSvg
            ? element.LocalName == "script" && name is "href" or XlinkHref
                ? TrustedKind.ScriptUrl
                : KindOfAttribute("", name)
            : element.IsMathMl
                ? KindOfAttribute("", name)
                : KindOfAttribute(element.LocalName, name);
        if (kind is not { } asked)
            return Text(realm, given);
        string owner = asked == TrustedKind.Script ? "Element" : InterfaceOf(element);
        string shown =
            name == XlinkHref ? "href"
            : name == "codebase" ? "codeBase"
            : name;
        return Checked(realm, given, asked, type, member, isMethod, $"{owner} {shown}");
    }

    private static string CheckedProperty(Realm realm, HtmlElement element, string name, JsValue given) =>
        KindOfAttribute(element.IsSvg ? "" : element.LocalName, name) is not null
            ? CheckedAttribute(realm, element, name, given, InterfaceOf(element), name)
            : Text(realm, given);

    private static string InterfaceOf(HtmlElement element) =>
        element.LocalName switch
        {
            "iframe" => "HTMLIFrameElement",
            "embed" => "HTMLEmbedElement",
            "object" => "HTMLObjectElement",
            _ => element.IsSvg ? "SVGScriptElement" : "HTMLScriptElement",
        };

    // What is to be the text of an element, which is code in a script.
    private static string CheckedCode(Realm realm, HtmlNode node, JsValue given, string member) =>
        node is not HtmlElement { LocalName: "script" } script
            ? Text(realm, given)
            : Checked(realm, given, TrustedKind.Script, InterfaceOf(script), member);

    private void GaveCode(HtmlNode node, string text)
    {
        if (node is not HtmlElement { LocalName: "script" } script || WrapperOf(script) is not { IsUnstarted: true } wrapper)
            return;
        Heap.Allocate(Heap.StringBytes(text.Length));
        wrapper.GivenCode = text;
    }

    // The scripts of markup that is parsed apart from the document run once they are in it.
    private void LetRun(HtmlNode parsed)
    {
        foreach (HtmlNode node in Walk(parsed))
            if (node is HtmlElement { LocalName: "script", IsSvg: false } script)
            {
                DomNode wrapper = This(Wrap(script));
                wrapper.IsUnstarted = wrapper.ForcesAsync = true;
                GaveCode(script, TextOf(script));
            }
    }

    // What a script runs that another put into the page, null where its text needed a policy's word and did not get it
    // (Trusted Types §4.6).
    private string? CodeToRun(DomNode wrapper, HtmlElement script)
    {
        string text = TextOf(script);
        if (!Page.WatchesTrustedTypes || text == (wrapper.GivenCode ?? ""))
            return text;
        try
        {
            return Checked(Realm, text, TrustedKind.Script, InterfaceOf(script), "text");
        }
        catch (JsException)
        {
            Page.Report(
                PageIssueKind.Script,
                "A script that another put into the page was not run: this document requires 'TrustedScript' assignment."
            );
            return null;
        }
    }

    /// <summary>Gets what a <c>javascript:</c> address runs, null where its text needed a policy's word and did not get it.</summary>
    /// <param name="code">The code of the address.</param>
    /// <returns>The code to run.</returns>
    internal string? CodeOfLink(string code)
    {
        try
        {
            return Checked(Realm, code, TrustedKind.Script, "Location", "href");
        }
        catch (JsException)
        {
            Page.Report(
                PageIssueKind.Script,
                "A javascript: address was not run: this document requires 'TrustedScript' assignment."
            );
            return null;
        }
    }

    /// <summary>Gets whether the page has a policy of its own that checks texts that become code.</summary>
    internal bool ChecksCode => _defaultTrustedPolicy?.Makers[(int)TrustedKind.Script] is not null;

    private void TraceTrusted(HeapTracer tracer)
    {
        foreach (string name in _trustedNames)
        {
            tracer.Add(Heap.ObjectBytes);
            tracer.VisitReference(name);
        }
    }

    private DomTrustedPolicy NewTrustedPolicy(ReadOnlySpan<JsValue> arguments)
    {
        const string Failed = "Failed to execute 'createPolicy' on 'TrustedTypePolicyFactory': ";
        RequireArguments(arguments, 1, "createPolicy", "TrustedTypePolicyFactory");
        string name = Text(Realm, arguments[0]);
        JsObject? options = Options(
            Argument(arguments, 1),
            Failed + "The provided value is not of type 'TrustedTypePolicyOptions'."
        );
        var makers = new JsFunction?[TrustedKinds.Length];
        for (int i = 0; i < makers.Length; i++)
        {
            string member = "create" + TrustedKinds[i];
            if (options?.Get(member) is not { IsUndefined: false } given)
                continue;
            makers[i] = given.ObjectOrNull is JsFunction maker
                ? maker
                : throw JsException.Type(
                    $"{Failed}Failed to read the '{member}' property from 'TrustedTypePolicyOptions': The given value is not a function."
                );
        }
        bool isTaken = _trustedNames.Contains(name);
        switch (Page.PolicyNameRefusal(name, isTaken))
        {
            case PolicyNameRefusal.Disallowed:
                throw JsException.Type($"{Failed}Policy \"{RuntimeIssues.Cut(name)}\" disallowed.");
            case PolicyNameRefusal.Taken:
                throw JsException.Type($"{Failed}Policy with name \"{RuntimeIssues.Cut(name)}\" already exists.");
        }
        if (!isTaken)
        {
            Heap.Allocate(Heap.ObjectBytes + Heap.StringBytes(name.Length));
            _trustedNames.Add(name);
        }
        var policy = new DomTrustedPolicy(_trustedPolicyPrototype, name, makers);
        if (name == "default")
        {
            _shared.Add(policy);
            _defaultTrustedPolicy = policy;
        }
        return policy;
    }

    private JsObject Trust(DomTrustedPolicy policy, TrustedKind kind, ReadOnlySpan<JsValue> arguments)
    {
        string member = "create" + TrustedKinds[(int)kind];
        if (policy.Makers[(int)kind] is not { } maker)
            throw JsException.Type(
                $"Failed to execute '{member}' on 'TrustedTypePolicy': Policy {RuntimeIssues.Cut(policy.Name)}'s TrustedTypePolicyOptions did not specify a '{member}' member."
            );
        JsValue[] given = arguments.ToArray();
        given[0] = Operations.ToStringValue(Realm, given[0]);
        JsValue made = maker.Call(JsValue.Undefined, given);
        string text = made.IsNullish ? "" : Text(Realm, made);
        return kind == TrustedKind.Script
            ? new JsTrustedCode(_trustedPrototypes[(int)kind], text)
            : new DomTrustedText(_trustedPrototypes[(int)kind], kind, text);
    }

    private static JsValue TrustedText(JsValue self, TrustedKind kind) =>
        TrustedTextOf(self, kind) ?? throw JsException.Type("Illegal invocation");

    // By what made it: a script can give any object the prototype of a trusted one.
    private static string? TrustedTextOf(JsValue given, TrustedKind kind) =>
        given.ObjectOrNull switch
        {
            JsTrustedCode code when kind == TrustedKind.Script => code.Text,
            DomTrustedText text when text.Kind == kind => text.Text,
            _ => null,
        };
}

/// <summary>What a trusted text is for.</summary>
internal enum TrustedKind
{
    /// <summary>It becomes markup.</summary>
    Html,

    /// <summary>It becomes code.</summary>
    Script,

    /// <summary>It is where a script's file is.</summary>
    ScriptUrl,
}

/// <summary>Why a page may make no policy of a name.</summary>
internal enum PolicyNameRefusal
{
    /// <summary>It may.</summary>
    None,

    /// <summary>A content policy does not name it.</summary>
    Disallowed,

    /// <summary>There is one already.</summary>
    Taken,
}

/// <summary>A <c>TrustedTypePolicy</c>: the functions of a page that check its texts, by what the texts are for.</summary>
internal sealed class DomTrustedPolicy(JsObject prototype, string name, JsFunction?[] makers) : JsObject(prototype)
{
    public string Name => name;

    public JsFunction?[] Makers => makers;

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.VisitReference(Name);
        foreach (JsFunction? maker in Makers)
            tracer.Visit(maker);
    }
}

/// <summary>A <c>TrustedHTML</c> or a <c>TrustedScriptURL</c>.</summary>
internal sealed class DomTrustedText(JsObject prototype, TrustedKind kind, string text) : JsObject(prototype)
{
    public TrustedKind Kind => kind;

    public string Text => text;

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.VisitReference(Text);
    }
}
