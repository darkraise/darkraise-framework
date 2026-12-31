using System.Buffers;
using Darkraise.Imaging.Svg;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

// The namespaces of elements and attributes (DOM §1.4). An attribute has no namespace of its own here: one of XLink, XML
// or XMLNS is the attribute of that prefix, as the parser writes it.
internal sealed partial class DomBindings
{
    internal const string HtmlNamespace = "http://www.w3.org/1999/xhtml";
    private const string MathMlNamespace = "http://www.w3.org/1998/Math/MathML";
    internal const string XlinkNamespace = "http://www.w3.org/1999/xlink";
    private const string XmlNamespace = "http://www.w3.org/XML/1998/namespace";
    private const string XmlnsNamespace = "http://www.w3.org/2000/xmlns/";

    private static readonly SearchValues<char> NotInElementNames = SearchValues.Create(" \t\n\f\r\0/>");

    internal static string? NamespaceOf(HtmlElement element) =>
        element.Foreign is { } foreign ? foreign.Namespace
        : element.IsSvg ? SvgDocument.Namespace
        : element.IsMathMl ? MathMlNamespace
        : HtmlNamespace;

    internal static string LocalNameOf(HtmlElement element) =>
        element.Foreign is { QualifiedName: var name } ? name[(name.IndexOf(':') + 1)..] : DomMarkup.NameOf(element);

    private static string? PrefixOf(HtmlElement element) =>
        element.Foreign is { QualifiedName: var name } && name.IndexOf(':') is > 0 and var colon ? name[..colon] : null;

    private static string? NamespaceArgument(Realm realm, JsValue value) =>
        value.IsNull || value.IsUndefined || Text(realm, value) is not { Length: > 0 } space ? null : space;

    // The standard's "validate and extract", with Chrome's messages.
    private (string? Prefix, string Local) QualifiedName(string? space, string name, string method, string type)
    {
        bool isElement = type == "Document";
        if (name.Length == 0)
            throw Invalid("The qualified name provided is empty.");
        int colon = name.IndexOf(':');
        if (colon == 0)
            throw Invalid($"The qualified name provided ('{name}') has an empty namespace prefix.");
        if (colon == name.Length - 1)
            throw Invalid($"The qualified name provided ('{name}') has an empty local name.");
        int bad = name.AsSpan().IndexOfAny(isElement ? NotInElementNames : NotInAttributeNames);
        if (bad < 0 && isElement && !IsValidName(name[(colon + 1)..]))
            bad = colon + 1;
        if (bad >= 0)
            throw Invalid($"The qualified name provided ('{name}') contains the invalid character '{name[bad]}'.");
        string? prefix = colon < 0 ? null : name[..colon];
        if (
            prefix is not null && space is null
            || prefix == "xml" && space != XmlNamespace
            || (prefix ?? name) == "xmlns" != (space == XmlnsNamespace)
        )
            throw Error(
                "NamespaceError",
                method,
                type,
                isElement
                    ? $"The namespace URI provided ('{space}') is not valid for the qualified name provided ('{name}')."
                    : $"'{space}' is an invalid namespace for attributes."
            );
        return (prefix, name[(colon + 1)..]);

        JsException Invalid(string message) => Error("InvalidCharacterError", method, type, message);
    }

    // The attribute a namespace and a local name stand for; null in a namespace no attribute is kept by.
    private static string? AttributeIn(string? space, string local) =>
        space switch
        {
            null => local,
            XlinkNamespace => "xlink:" + local,
            XmlNamespace => "xml:" + local,
            XmlnsNamespace => local == "xmlns" ? local : "xmlns:" + local,
            _ => null,
        };

    private void AddNamespacedAttributes(JsObject p)
    {
        Method(
            p,
            "getAttributeNS",
            2,
            static (realm, self, arguments) =>
            {
                HtmlElement element = ElementThis(self);
                return
                    AttributeArgument(realm, arguments, "getAttributeNS") is { } name
                    && element.GetAttributeValue(name) is { } value
                    ? value
                    : JsValue.Null;
            }
        );
        Method(
            p,
            "hasAttributeNS",
            2,
            static (realm, self, arguments) =>
            {
                HtmlElement element = ElementThis(self);
                return AttributeArgument(realm, arguments, "hasAttributeNS") is { } name && element.HasAttribute(name);
            }
        );
        Method(
            p,
            "setAttributeNS",
            3,
            static (realm, self, arguments) =>
            {
                HtmlElement element = ElementThis(self);
                RequireArguments(arguments, 3, "setAttributeNS", "Element");
                string? space = NamespaceArgument(realm, arguments[0]);
                string name = Text(realm, arguments[1]);
                string value = Text(realm, arguments[2]);
                (_, string local) = Of(realm).QualifiedName(space, name, "setAttributeNS", "Element");
                SetAttribute(element, AsciiLower(AttributeIn(space, local) ?? name), value);
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "removeAttributeNS",
            2,
            static (realm, self, arguments) =>
            {
                HtmlElement element = ElementThis(self);
                if (AttributeArgument(realm, arguments, "removeAttributeNS") is { } name)
                    RemoveAttribute(element, name);
                return JsValue.Undefined;
            }
        );
    }

    private static string? AttributeArgument(Realm realm, ReadOnlySpan<JsValue> arguments, string method)
    {
        RequireArguments(arguments, 2, method, "Element");
        string? space = NamespaceArgument(realm, arguments[0]);
        return AttributeIn(space, Text(realm, arguments[1]));
    }
}
