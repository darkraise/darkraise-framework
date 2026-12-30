using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

// The members of popovers, and of the buttons that open and close them and dialogs.
internal sealed partial class DomBindings
{
    private void AddPopovers(JsObject p)
    {
        Getter(
            p,
            "popover",
            static (_, self, _) =>
                ElementThis(self).GetAttributeValue("popover") is not { } mode
                    ? JsValue.Null
                    : mode.ToLowerInvariant() switch
                    {
                        "" or "auto" => "auto",
                        "hint" => "hint",
                        _ => "manual",
                    },
            static (realm, self, arguments) =>
            {
                HtmlElement element = ElementThis(self);
                JsValue mode = Argument(arguments, 0);
                if (mode.IsNullish)
                    RemoveAttribute(element, "popover");
                else
                    SetAttribute(element, "popover", Text(realm, mode));
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "showPopover",
            0,
            static (realm, self, arguments) =>
            {
                HtmlElement? source = SourceOf(Argument(arguments, 0), "showPopover", "ShowPopoverOptions");
                Of(realm).ShowPopover(ElementThis(self), source, "showPopover");
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "hidePopover",
            0,
            static (realm, self, _) =>
            {
                HtmlElement element = ElementThis(self);
                if (!element.HasAttribute("popover"))
                    throw Of(realm)
                        .Error(
                            "NotSupportedError",
                            "hidePopover",
                            "HTMLElement",
                            "Not supported on elements that are not popovers. This might have been the result of the \"beforetoggle\" event handler changing the state of this popover."
                        );
                Of(realm).Page.HidePopover(element);
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "togglePopover",
            0,
            static (realm, self, arguments) =>
            {
                const string Name = "togglePopover";
                HtmlElement element = ElementThis(self);
                DomBindings dom = Of(realm);
                JsValue given = Argument(arguments, 0);
                HtmlElement? source = null;
                JsValue force = given;
                if (given.ObjectOrNull is { } options)
                {
                    force = options.Get("force");
                    source = SourceOf(given, Name, "TogglePopoverOptions");
                }
                bool isOpen = dom.Page.IsPopoverOpen(element);
                bool opens = force.IsNullish ? !isOpen : Operations.ToBoolean(force);
                if (opens && !isOpen)
                    dom.ShowPopover(element, source, Name);
                else if (!element.HasAttribute("popover"))
                    throw dom.Error("NotSupportedError", Name, "HTMLElement", NoPopover);
                else if (isOpen && !opens)
                    dom.Page.HidePopover(element);
                return dom.Page.IsPopoverOpen(element);
            }
        );
    }

    private const string NoPopover = "Not supported on elements that are not popovers.";

    private void ShowPopover(HtmlElement element, HtmlElement? source, string method)
    {
        if (!element.HasAttribute("popover"))
            throw Error("NotSupportedError", method, "HTMLElement", NoPopover);
        if (Page.IsPopoverOpen(element))
            return;
        if (RootOf(element) is not HtmlDocument)
            throw Error("InvalidStateError", method, "HTMLElement", "Invalid on disconnected popover elements.");
        if (element.LocalName == "dialog" && element.HasAttribute("open"))
            throw Error(
                "InvalidStateError",
                method,
                "HTMLElement",
                "The dialog is already open as a dialog, and therefore cannot be opened as a popover."
            );
        Page.ShowPopover(element, source);
    }

    private static HtmlElement? SourceOf(JsValue given, string method, string type)
    {
        string failed = $"Failed to execute '{method}' on 'HTMLElement': ";
        if (
            Options(given, $"{failed}The provided value is not of type '{type}'.")?.Get("source")
            is not { IsUndefined: false } source
        )
            return null;
        return (source.ObjectOrNull as DomNode)?.Node as HtmlElement
            ?? throw JsException.Type(
                $"{failed}Failed to read the 'source' property from '{type}': Failed to convert value to 'HTMLElement'."
            );
    }

    private void AddInvoker(JsObject p, string type)
    {
        TargetElement(p, type, "popoverTargetElement", "popovertarget");
        Getter(
            p,
            "popoverTargetAction",
            static (_, self, _) => PopoverActionOf(ElementThis(self)),
            static (realm, self, arguments) =>
            {
                SetAttribute(ElementThis(self), "popovertargetaction", Text(realm, Argument(arguments, 0)));
                return JsValue.Undefined;
            }
        );
        if (type != "HTMLButtonElement")
            return;
        TargetElement(p, type, "commandForElement", "commandfor");
        Getter(
            p,
            "command",
            static (_, self, _) => CommandOf(ElementThis(self)),
            static (realm, self, arguments) =>
            {
                SetAttribute(ElementThis(self), "command", Text(realm, Argument(arguments, 0)));
                return JsValue.Undefined;
            }
        );
    }

    // An element named by its id in an attribute, or given by a script, which leaves the attribute empty.
    private void TargetElement(JsObject p, string type, string name, string attribute) =>
        Getter(
            p,
            name,
            (realm, self, _) => Of(realm).Wrap(Of(realm).TargetOf(ElementThis(self), attribute)),
            (_, self, arguments) =>
            {
                HtmlElement element = ElementThis(self);
                JsValue given = Argument(arguments, 0);
                if (given.IsNullish)
                {
                    RemoveAttribute(element, attribute);
                    return JsValue.Undefined;
                }
                HtmlElement target =
                    (given.ObjectOrNull as DomNode)?.Node as HtmlElement
                    ?? throw JsException.Type(
                        $"Failed to set the '{name}' property on '{type}': Failed to convert value to 'Element'."
                    );
                SetAttribute(element, attribute, "");
                DomNode wrapper = ElementWrapper(self);
                if (attribute == "commandfor")
                    wrapper.CommandTarget = target;
                else
                    wrapper.PopoverTarget = target;
                return JsValue.Undefined;
            }
        );

    internal HtmlElement? TargetOf(HtmlElement element, string attribute)
    {
        if (element.LocalName is not ("button" or "input") || element.GetAttributeValue(attribute) is not { } id)
            return null;
        DomNode? wrapper = WrapperOf(element);
        HtmlElement? given = attribute == "commandfor" ? wrapper?.CommandTarget : wrapper?.PopoverTarget;
        if (given is not null)
            return ReferenceEquals(RootOf(given), RootOf(element)) ? given : null;
        return id.Length > 0 && RootOf(element) is HtmlDocument document ? ById(document, id) : null;
    }

    // What a script gave holds until the attribute is written.
    private void TargetAttributeChanged(HtmlElement element, string name)
    {
        if (element.LocalName is not ("button" or "input") || WrapperOf(element) is not { } wrapper)
            return;
        if (name.Equals("popovertarget", StringComparison.OrdinalIgnoreCase))
            wrapper.PopoverTarget = null;
        else if (name.Equals("commandfor", StringComparison.OrdinalIgnoreCase))
            wrapper.CommandTarget = null;
    }

    internal static string PopoverActionOf(HtmlElement button) =>
        (button.GetAttributeValue("popovertargetaction") ?? "").ToLowerInvariant() switch
        {
            "show" => "show",
            "hide" => "hide",
            _ => "toggle",
        };

    // A button's command, a page's own with its dashes as written; empty for one that is none.
    internal static string CommandOf(HtmlElement button)
    {
        string command = button.GetAttributeValue("command") ?? "";
        if (command.StartsWith("--", StringComparison.Ordinal))
            return command;
        return command.ToLowerInvariant() switch
        {
            "show-popover" => "show-popover",
            "hide-popover" => "hide-popover",
            "toggle-popover" => "toggle-popover",
            "show-modal" => "show-modal",
            "close" => "close",
            "request-close" => "request-close",
            _ => "",
        };
    }
}
