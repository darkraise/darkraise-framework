using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

// Trusted Types §2: texts that a policy of the page made, for the places where a text becomes markup, code or a script's address.
internal sealed partial class DomBindings
{
    private static readonly string[] TrustedKinds = ["HTML", "Script", "ScriptURL"];

    private readonly HashSet<string> _trustedNames = new(StringComparer.Ordinal);
    private readonly JsObject[] _trustedPrototypes = new JsObject[3];
    private JsObject _trustedPolicyPrototype = null!;
    private JsObject? _defaultTrustedPolicy;

    private void AddTrustedTypes()
    {
        for (int i = 0; i < TrustedKinds.Length; i++)
        {
            string type = "Trusted" + TrustedKinds[i];
            JsObject p = _trustedPrototypes[i] = new JsObject(Realm.ObjectPrototype);
            Interface(type, p, null, null);
            foreach (string name in new[] { "toString", "toJSON" })
                Method(p, name, 0, (_, self, _) => TrustedText(self, p));
        }

        JsObject policy = _trustedPolicyPrototype = new JsObject(Realm.ObjectPrototype);
        Interface("TrustedTypePolicy", policy, null, null);
        Getter(policy, "name", static (_, self, _) => Receiver<DomTrustedPolicy>(self).Name);
        for (int i = 0; i < TrustedKinds.Length; i++)
        {
            int kind = i;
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
            JsObject p = _trustedPrototypes[i];
            string name = "is" + TrustedKinds[i];
            Method(
                factory,
                name,
                1,
                (_, _, arguments) =>
                {
                    RequireArguments(arguments, 1, name, "TrustedTypePolicyFactory");
                    return TrustedTextOf(arguments[0].ObjectOrNull, p) is not null;
                }
            );
        }
        Getter(factory, "emptyHTML", Always(new DomTrustedText(_trustedPrototypes[0], "")));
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
                    int? kind =
                        asked == "getPropertyType"
                            ? KindOfProperty(element, member)
                            : KindOfAttribute(element, member.ToLowerInvariant());
                    return kind is { } known ? "Trusted" + TrustedKinds[known] : JsValue.Null;
                }
            );
        Getter(Realm.GlobalObject, "trustedTypes", Always(new JsObject(factory)));
    }

    private static int? KindOfAttribute(string element, string name) =>
        (element, name) switch
        {
            ("iframe", "srcdoc") => 0,
            ("script", "src") => 2,
            _ => name.StartsWith("on", StringComparison.Ordinal) && HandlerEvents.Contains(name[2..]) ? 1 : null,
        };

    private static int? KindOfProperty(string element, string name) =>
        (element, name) switch
        {
            (_, "innerHTML" or "outerHTML") or ("iframe", "srcdoc") => 0,
            ("script", "text" or "textContent" or "innerText") => 1,
            ("script", "src") => 2,
            _ => null,
        };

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

    private JsObject Trust(DomTrustedPolicy policy, int kind, ReadOnlySpan<JsValue> arguments)
    {
        string member = "create" + TrustedKinds[kind];
        if (policy.Makers[kind] is not { } maker)
            throw JsException.Type(
                $"Failed to execute '{member}' on 'TrustedTypePolicy': Policy {RuntimeIssues.Cut(policy.Name)}'s TrustedTypePolicyOptions did not specify a '{member}' member."
            );
        JsValue[] given = arguments.ToArray();
        given[0] = Operations.ToStringValue(Realm, given[0]);
        JsValue made = maker.Call(JsValue.Undefined, given);
        string text = made.IsNullish ? "" : Text(Realm, made);
        return kind == 1 ? new JsTrustedCode(_trustedPrototypes[kind], text) : new DomTrustedText(_trustedPrototypes[kind], text);
    }

    private static JsValue TrustedText(JsValue self, JsObject prototype) =>
        TrustedTextOf(self.ObjectOrNull, prototype) ?? throw JsException.Type("Illegal invocation");

    private static string? TrustedTextOf(JsObject? item, JsObject prototype) =>
        !ReferenceEquals(item?.Prototype, prototype) ? null
        : item is JsTrustedCode code ? code.Text
        : (item as DomTrustedText)?.Text;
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
        foreach (JsFunction? maker in Makers)
            tracer.Visit(maker);
    }
}

/// <summary>A <c>TrustedHTML</c> or a <c>TrustedScriptURL</c>.</summary>
internal sealed class DomTrustedText(JsObject prototype, string text) : JsObject(prototype)
{
    public string Text => text;
}
