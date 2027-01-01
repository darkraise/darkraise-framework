using System.Globalization;
using Darkraise.Css;
using Darkraise.Css.Selectors;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Networking;

namespace Darkraise.Web.Bindings;

// The members of single elements: form fields and forms, links, images, templates, details and dialogs. A field's value
// and checkedness are the page's (FormFieldState), as the user sees them.
internal sealed partial class DomBindings
{
    private readonly Dictionary<string, JsObject> _elementPrototypes = new(StringComparer.Ordinal);

    // The elements whose interface a prototype is: its members refuse any other receiver.
    private readonly Dictionary<JsObject, string[]> _tagsOf = new(ReferenceEqualityComparer.Instance);

    private NativeCall Branded(JsObject target, NativeCall call)
    {
        if (!_tagsOf.TryGetValue(target, out string[]? tags))
            return call;
        return (realm, self, arguments) =>
            tags.Contains(ElementThis(self).LocalName)
                ? call(realm, self, arguments)
                : throw JsException.Type("Illegal invocation");
    }

    private JsObject ElementType(string name, params string[] tags)
    {
        var prototype = new JsObject(HtmlElementPrototype);
        Interface(
            name,
            prototype,
            (JsObject)HtmlElementPrototype.Get("constructor").ObjectOrNull!,
            (realm, _, newTarget) => Of(realm).NewElement(name, tags, newTarget)
        );
        foreach (string tag in tags)
            _elementPrototypes[tag] = prototype;
        _tagsOf[prototype] = tags;
        return prototype;
    }

    // The elements of an inline svg that are drawn.
    private static readonly string[] ShapeTags =
    [
        "svg",
        "g",
        "path",
        "rect",
        "circle",
        "ellipse",
        "line",
        "polyline",
        "polygon",
        "image",
        "text",
        "tspan",
        "use",
        "switch",
        "foreignobject",
    ];

    private void AddElementTypes()
    {
        AddValidityState();
        AddInput(ElementType("HTMLInputElement", "input"));
        AddTextArea(ElementType("HTMLTextAreaElement", "textarea"));
        AddSelect(ElementType("HTMLSelectElement", "select"));
        AddOption(ElementType("HTMLOptionElement", "option"));
        JsObject button = ElementType("HTMLButtonElement", "button");
        AddFormMember(button);
        Reflect(button, "value");
        FieldType(button, static (_, e) => ButtonType(e));
        AddInvoker(button, "HTMLButtonElement");
        AddFormOverrides(button);
        JsObject fieldset = ElementType("HTMLFieldSetElement", "fieldset");
        Reflect(fieldset, "name");
        ReflectBoolean(fieldset, "disabled");
        AddValidation(fieldset);
        Getter(fieldset, "type", static (_, _, _) => "fieldset");
        Getter(fieldset, "form", static (realm, self, _) => Of(realm).Wrap(FormOf(ElementThis(self))));
        Getter(
            fieldset,
            "elements",
            static (_, self, _) =>
                ElementWrapper(self)
                    .List(
                        "elements",
                        static node =>
                            node.Dom.Collection(node.Node, static root => Collect(root, IsListed), () => node.Dom.ElementVersion)
                    )
                    .AsValue()
        );
        ReflectBoolean(ElementType("HTMLOptGroupElement", "optgroup"), "disabled");
        JsObject label = ElementType("HTMLLabelElement", "label");
        Reflect(label, "htmlFor", "for");
        AddForm(ElementType("HTMLFormElement", "form"));
        AddAnchor(ElementType("HTMLAnchorElement", "a"));
        AddImage(ElementType("HTMLImageElement", "img"));
        AddFrame(ElementType("HTMLIFrameElement", "iframe"));
        AddLink(ElementType("HTMLLinkElement", "link"));
        AddBase(ElementType("HTMLBaseElement", "base"));
        AddStyle(ElementType("HTMLStyleElement", "style"));
        AddScript(ElementType("HTMLScriptElement", "script"));
        JsObject template = ElementType("HTMLTemplateElement", "template");
        Getter(
            template,
            "content",
            static (realm, self, _) =>
            {
                DomBindings dom = Of(realm);
                HtmlDocumentFragment? content = ElementThis(self).TemplateContent;
                if (content is not null && content.RuntimeData is null)
                    dom.RememberNames(content);
                return dom.Wrap(content);
            }
        );
        JsObject details = ElementType("HTMLDetailsElement", "details");
        ReflectBoolean(details, "open");
        Reflect(details, "name");
        AddDialog(ElementType("HTMLDialogElement", "dialog"));
        JsObject progress = ElementType("HTMLProgressElement", "progress");
        Number(progress, "value", static e => Gauge.Progress(e).Value, static value => Math.Max(0, value));
        Number(progress, "max", static e => Gauge.Progress(e).Maximum, static value => value > 0 ? value : null);
        Getter(
            progress,
            "position",
            static (_, self, _) =>
            {
                HtmlElement element = ElementThis(self);
                Gauge gauge = Gauge.Progress(element);
                return element.HasAttribute("value") ? gauge.Value / gauge.Maximum : -1;
            }
        );
        JsObject meter = ElementType("HTMLMeterElement", "meter");
        Number(meter, "value", static e => Gauge.Meter(e).Value);
        Number(meter, "min", static e => Gauge.Meter(e).Minimum);
        Number(meter, "max", static e => Gauge.Meter(e).Maximum);
        Number(meter, "low", static e => Gauge.Meter(e).Low);
        Number(meter, "high", static e => Gauge.Meter(e).High);
        Number(meter, "optimum", static e => Gauge.Meter(e).Optimum);
        AddOutput(ElementType("HTMLOutputElement", "output"));
        JsObject list = ElementType("HTMLOListElement", "ol");
        ReflectNumber(list, "start", "start", static _ => 1);
        ReflectBoolean(list, "reversed");
        Reflect(list, "type");
        JsObject item = ElementType("HTMLLIElement", "li");
        ReflectNumber(item, "value", "value", static _ => 0);
        AddTableTypes();
        foreach (JsObject labelled in new[] { button, progress, meter })
            AddLabels(labelled);
        Getter(label, "control", static (realm, self, _) => Of(realm).Wrap(ControlOf(ElementThis(self))));
        Getter(
            label,
            "form",
            static (realm, self, _) =>
                Of(realm).Wrap(ControlOf(ElementThis(self)) is { } control && IsListed(control) ? FormOf(control) : null)
        );
    }

    // The labels of a control, live; null for a hidden input, which takes none.
    private void AddLabels(JsObject p) =>
        Getter(
            p,
            "labels",
            static (realm, self, _) =>
                IsLabelable(ElementThis(self))
                    ? ElementWrapper(self)
                        .List(
                            "labels",
                            static node =>
                                DomList.Live(
                                    node.Dom.NodeListPrototype,
                                    node.Dom,
                                    node.Node,
                                    control => node.Dom.LabelsOf((HtmlElement)control),
                                    () => node.Dom.NameVersion
                                )
                        )
                        .AsValue()
                    : JsValue.Null
        );

    // An output's value is its text; the default value a reset gives back is the text until the value is set.
    private void AddOutput(JsObject p)
    {
        AddValidation(p);
        Reflect(p, "name");
        Getter(
            p,
            "htmlFor",
            static (realm, self, _) =>
            {
                DomNode node = ElementWrapper(self);
                return (node.HtmlFor ??= new DomTokens(Of(realm)._tokenListPrototype, (HtmlElement)node.Node, "for")).AsValue();
            },
            static (realm, self, arguments) =>
            {
                SetAttribute(ElementThis(self), "for", Text(realm, Argument(arguments, 0)));
                return JsValue.Undefined;
            }
        );
        AddLabels(p);
        Getter(p, "form", static (realm, self, _) => Of(realm).Wrap(FormOf(ElementThis(self))));
        Getter(p, "type", static (_, _, _) => "output");
        Getter(
            p,
            "value",
            static (_, self, _) => TextContent(ElementThis(self)),
            static (realm, self, arguments) =>
            {
                DomNode node = ElementWrapper(self);
                string text = Text(realm, Argument(arguments, 0));
                node.DefaultValue ??= TextContent(node.Node).ToString();
                Of(realm).SetContent(node.Node, text);
                return JsValue.Undefined;
            }
        );
        Getter(
            p,
            "defaultValue",
            static (_, self, _) => ElementWrapper(self).DefaultValue is { } value ? value : TextContent(ElementThis(self)),
            static (realm, self, arguments) =>
            {
                DomNode node = ElementWrapper(self);
                string text = Text(realm, Argument(arguments, 0));
                if (node.DefaultValue is null)
                    Of(realm).SetContent(node.Node, text);
                else
                    node.DefaultValue = text;
                return JsValue.Undefined;
            }
        );
    }

    internal void ResetOutput(HtmlElement output)
    {
        if (WrapperOf(output) is not { DefaultValue: { } text } node)
            return;
        node.DefaultValue = null;
        SetContent(output, text);
    }

    // A number an attribute holds; accept gives what a set writes, null for nothing.
    private void Number(JsObject prototype, string name, Func<HtmlElement, double> read, Func<double, double?>? accept = null) =>
        Getter(
            prototype,
            name,
            (_, self, _) => read(ElementThis(self)),
            (realm, self, arguments) =>
            {
                HtmlElement element = ElementThis(self);
                double value = Operations.ToNumber(realm, Argument(arguments, 0));
                if (!double.IsFinite(value))
                    throw JsException.Type(
                        $"Failed to set the '{name}' property on '{(element.LocalName == "meter" ? "HTMLMeterElement" : "HTMLProgressElement")}': The provided double value is non-finite."
                    );
                if ((accept is null ? value : accept(value)) is { } accepted)
                    SetAttribute(element, name, Operations.ToString(realm, accepted));
                return JsValue.Undefined;
            }
        );

    // A form control's form: the one its form attribute names, else the one around it.
    internal static HtmlElement? FormOf(HtmlElement element)
    {
        if (!IsListed(element) && element.LocalName is not ("img" or "option"))
            return null;
        if (element.GetAttributeValue("form") is { } id && IsInPage(element))
            return NamedBeside(element, id) is { LocalName: "form" } named ? named : null;
        for (HtmlElement? e = element.ParentElement; e is not null; e = e.ParentElement)
        {
            Heap.Step();
            if (e.LocalName == "form")
                return e;
        }
        return null;
    }

    // HTML's listed elements: those a form counts among its own.
    internal static bool IsListed(HtmlElement element) =>
        element.LocalName is "button" or "fieldset" or "input" or "object" or "output" or "select" or "textarea"
        || element.IsFormAssociated;

    // What every form control has.
    private void AddFormMember(JsObject p)
    {
        Reflect(p, "name");
        ReflectBoolean(p, "disabled");
        ReflectBoolean(p, "autofocus");
        AddValidation(p);
        Getter(p, "form", static (realm, self, _) => Of(realm).Wrap(FormOf(ElementThis(self))));
    }

    private void FieldType(JsObject p, Func<DomBindings, HtmlElement, string> type) =>
        Getter(
            p,
            "type",
            (realm, self, _) => type(Of(realm), ElementThis(self)),
            static (realm, self, arguments) =>
            {
                HtmlElement element = ElementThis(self);
                // A text area's and a select's types are fixed.
                if (element.LocalName is "input" or "button")
                    SetAttribute(element, "type", Text(realm, Argument(arguments, 0)));
                return JsValue.Undefined;
            }
        );

    internal static string InputType(HtmlElement element)
    {
        string type = (element.GetAttributeValue("type") ?? "").ToLowerInvariant();
        return
            type
                is "button"
                    or "checkbox"
                    or "color"
                    or "date"
                    or "datetime-local"
                    or "email"
                    or "file"
                    or "hidden"
                    or "image"
                    or "month"
                    or "number"
                    or "password"
                    or "radio"
                    or "range"
                    or "reset"
                    or "search"
                    or "submit"
                    or "tel"
                    or "time"
                    or "url"
                    or "week"
            ? type
            : "text";
    }

    internal static string ButtonType(HtmlElement element) =>
        (element.GetAttributeValue("type") ?? "").ToLowerInvariant() switch
        {
            "button" => "button",
            "reset" => "reset",
            _ => "submit",
        };

    // A field's state; the wrapper keeps it, so that the text a script puts there is measured with the live heap.
    private FormFieldState? FieldOf(JsValue self)
    {
        DomNode node = ElementWrapper(self);
        node.Field = Page.FieldOf((HtmlElement)node.Node);
        return node.Field;
    }

    // A copy of an input or a text area holds what a script or the user put there, as the copied one does (HTML's cloning
    // steps); the two trees are walked side by side.
    private void CopyFields(HtmlNode source, HtmlNode copy)
    {
        var pending = new Stack<(HtmlNode Source, HtmlNode Copy)>();
        pending.Push((source, copy));
        while (pending.TryPop(out (HtmlNode Source, HtmlNode Copy) pair))
        {
            Heap.Step();
            if (pair is (HtmlElement marked, HtmlElement unmarked) && PasswordMark.IsSet(marked))
                PasswordMark.Set(unmarked);
            if (
                pair.Source is HtmlElement { LocalName: "input" or "textarea" } element
                && Page.FieldOf(element) is { } field
                && (field.IsDirty || field.IsCheckedDirty || field.IsIndeterminate)
                && FieldOf(Wrap(pair.Copy)) is { } copied
            )
                copied.CopyFrom(field);
            for (
                (HtmlNode? from, HtmlNode? to) = (pair.Source.FirstChild, pair.Copy.FirstChild);
                from is not null && to is not null;
                (from, to) = (from.NextSibling, to.NextSibling)
            )
                pending.Push((from, to));
            if (
                pair is
                (HtmlElement { CreatedTemplateContent: { } content }, HtmlElement { CreatedTemplateContent: { } copiedContent })
            )
                pending.Push((content, copiedContent));
        }
    }

    private void AddInput(JsObject p)
    {
        AddFormOverrides(p);
        Reflect(p, "pattern");
        AddFormMember(p);
        AddLabels(p);
        AddInvoker(p, "HTMLInputElement");
        PositiveNumber(p, "size", 20);
        ReflectBoolean(p, "multiple");
        AddTextField(p);
        FieldType(p, static (_, e) => InputType(e));
        Getter(p, "value", static (realm, self, _) => Of(realm).InputValue(self), SetInputValue);
        Reflect(p, "defaultValue", "value");
        Getter(
            p,
            "checked",
            static (realm, self, _) =>
                Of(realm).FieldOf(self) is { IsCheckable: true } field
                    ? field.IsChecked
                    : ElementThis(self).HasAttribute("checked"),
            static (realm, self, arguments) =>
            {
                DomBindings dom = Of(realm);
                if (dom.FieldOf(self) is { IsCheckable: true } field)
                    dom.Page.SetChecked(field, Operations.ToBoolean(Argument(arguments, 0)));
                return JsValue.Undefined;
            }
        );
        ReflectBoolean(p, "defaultChecked", "checked");
        AddFileList(p);
        Getter(
            p,
            "indeterminate",
            static (realm, self, _) => Of(realm).FieldOf(self)?.IsIndeterminate == true,
            static (realm, self, arguments) =>
            {
                DomBindings dom = Of(realm);
                if (dom.FieldOf(self) is { } field)
                    dom.Page.SetIndeterminate(field, Operations.ToBoolean(Argument(arguments, 0)));
                return JsValue.Undefined;
            }
        );
        Step(p, "stepUp", 1);
        Step(p, "stepDown", -1);
        foreach (string name in new[] { "min", "max", "step", "alt", "accept" })
            Reflect(p, name);
        Getter(
            p,
            "valueAsNumber",
            static (realm, self, _) =>
            {
                string type = InputType(ElementThis(self));
                double? number =
                    type is "number" or "range" ? FormFieldState.ParseNumber(Of(realm).InputValue(self))
                    : DateFieldValue.Is(type) ? DateFieldValue.Parse(type, Of(realm).InputValue(self))
                    : null;
                return number ?? double.NaN;
            },
            static (realm, self, arguments) =>
            {
                string type = InputType(ElementThis(self));
                double number = Operations.ToNumber(realm, Argument(arguments, 0));
                if (double.IsInfinity(number))
                    throw JsException.Type(
                        "Failed to set the 'valueAsNumber' property on 'HTMLInputElement': The value provided is infinite."
                    );
                if (type is not ("number" or "range") && !DateFieldValue.Is(type))
                    throw realm.DomException(
                        "InvalidStateError",
                        "Failed to set the 'valueAsNumber' property on 'HTMLInputElement': This input element does not support Number values."
                    );
                string text =
                    double.IsNaN(number) ? ""
                    : DateFieldValue.Is(type) ? DateFieldValue.Format(type, number)
                    : Operations.ToString(realm, number);
                return SetInputValue(realm, self, [text]);
            }
        );
    }

    // stepUp and stepDown.
    private void Step(JsObject p, string name, int direction) =>
        Method(
            p,
            name,
            0,
            (realm, self, arguments) =>
            {
                HtmlElement element = ElementThis(self);
                JsValue given = Argument(arguments, 0);
                int count = given.IsUndefined ? 1 : Operations.ToInt32(Operations.ToNumber(realm, given));
                DomBindings dom = Of(realm);
                string type = InputType(element);
                string? refusal =
                    type is not ("number" or "range") && !DateFieldValue.Is(type) ? "This form element is not steppable."
                    : (element.GetAttributeValue("step") ?? "").Equals("any", StringComparison.OrdinalIgnoreCase)
                        ? "This form element does not have an allowed value step."
                    : null;
                if (refusal is not null)
                    throw dom.Error("InvalidStateError", name, "HTMLInputElement", refusal);
                if (dom.FieldOf(self) is { } field && field.Stepped(unchecked(count * direction)) is { } value)
                    dom.SetFieldText(field, value);
                return JsValue.Undefined;
            }
        );

    private string InputValue(JsValue self) =>
        FieldOf(self) is { IsCheckable: false } field ? field.Value
        : ElementThis(self).GetAttributeValue("value") is { } value ? value
        : InputType(ElementThis(self)) is "checkbox" or "radio" ? "on"
        : "";

    private static JsValue SetInputValue(Realm realm, JsValue self, ReadOnlySpan<JsValue> arguments)
    {
        HtmlElement element = ElementThis(self);
        string text = TextOrEmpty(realm, Argument(arguments, 0));
        DomBindings dom = Of(realm);
        if (dom.FieldOf(self) is not { IsCheckable: false } field)
        {
            SetAttribute(element, "value", text);
            return JsValue.Undefined;
        }
        dom.SetFieldText(field, text);
        return JsValue.Undefined;
    }

    private void SetFieldText(FormFieldState field, string text)
    {
        Heap.StepText(text.Length);
        if (field.Kind == FormFieldKind.Color)
            ChargeCss(text);
        text = field.Sanitize(text);
        bool changed = field.Value != text;
        field.IsDirty = true;
        field.SetText(text);
        if (changed)
            Page.FieldSet(field);
    }

    // The members a text field and a text area share.
    private void AddTextField(JsObject p)
    {
        Reflect(p, "placeholder");
        Reflect(p, "autocomplete");
        ReflectBoolean(p, "readOnly");
        ReflectBoolean(p, "required");
        ReflectNumber(p, "maxLength", "maxlength", static _ => -1);
        ReflectNumber(p, "minLength", "minlength", static _ => -1);
        SelectionEdge(
            p,
            "selectionStart",
            static field => field.SelectionStart,
            static (field, at) => (at, Math.Max(at, field.SelectionEnd))
        );
        SelectionEdge(
            p,
            "selectionEnd",
            static field => field.SelectionEnd,
            static (field, at) => (Math.Min(at, field.SelectionStart), at)
        );
        Method(
            p,
            "select",
            0,
            static (realm, self, _) =>
            {
                DomBindings dom = Of(realm);
                HtmlElement element = ElementThis(self);
                if (IsInPage(element))
                    dom.Page.Focus(element, scroll: false);
                // A focus listener may have changed the field.
                if (dom.FieldOf(self) is { IsText: true } field)
                    dom.SetSelection(field, 0, field.Value.Length);
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "setSelectionRange",
            2,
            static (realm, self, arguments) =>
            {
                DomBindings dom = Of(realm);
                RequireSelection(realm, self, "execute 'setSelectionRange' on");
                if (dom.FieldOf(self) is { IsText: true } field)
                    dom.SetSelection(field, Position(realm, arguments, 0), Position(realm, arguments, 1));
                return JsValue.Undefined;
            }
        );
    }

    // The fields whose selection scripts read and set: of the inputs, those of plain text.
    private static bool HasSelection(HtmlElement element) =>
        element.LocalName == "textarea" || InputType(element) is "text" or "search" or "url" or "tel" or "password";

    private static void RequireSelection(Realm realm, JsValue self, string what)
    {
        HtmlElement element = ElementThis(self);
        if (!HasSelection(element))
            throw realm.DomException(
                "InvalidStateError",
                $"Failed to {what} 'HTMLInputElement': The input element's type ('{InputType(element)}') does not support selection."
            );
    }

    private static int Position(Realm realm, ReadOnlySpan<JsValue> arguments, int index) =>
        (int)Math.Clamp(Operations.ToIntegerOrInfinity(Operations.ToNumber(realm, Argument(arguments, index))), 0, int.MaxValue);

    private void SetSelection(FormFieldState field, int start, int end)
    {
        end = Math.Min(end, field.Value.Length);
        start = Math.Min(start, end);
        field.SelectionsAsked++;
        if ((start, end) == (field.SelectionStart, field.SelectionEnd))
            return;
        (field.SelectionStart, field.SelectionEnd) = (start, end);
        Page.FieldSet(field);
        Queue(field.Element, EventInterface.Event, "select", bubbles: true);
    }

    private void SelectionEdge(
        JsObject p,
        string name,
        Func<FormFieldState, int> read,
        Func<FormFieldState, int, (int Start, int End)> write
    ) =>
        Getter(
            p,
            name,
            (realm, self, _) =>
                HasSelection(ElementThis(self)) && Of(realm).FieldOf(self) is { IsText: true } field ? read(field) : JsValue.Null,
            (realm, self, arguments) =>
            {
                RequireSelection(realm, self, $"set the '{name}' property on");
                DomBindings dom = Of(realm);
                if (dom.FieldOf(self) is { IsText: true } field)
                {
                    (int start, int end) = write(field, Position(realm, arguments, 0));
                    dom.SetSelection(field, start, end);
                }
                return JsValue.Undefined;
            }
        );

    private void AddTextArea(JsObject p)
    {
        AddFormMember(p);
        AddTextField(p);
        AddLabels(p);
        FieldType(p, static (_, _) => "textarea");
        PositiveNumber(p, "rows", 2);
        PositiveNumber(p, "cols", 20);
        Getter(p, "textLength", static (realm, self, _) => Of(realm).FieldOf(self)?.Value.Length ?? 0);
        Getter(
            p,
            "value",
            static (realm, self, _) => Of(realm).FieldOf(self)?.Value ?? "",
            static (realm, self, arguments) =>
            {
                string text = TextOrEmpty(realm, Argument(arguments, 0));
                DomBindings dom = Of(realm);
                if (dom.FieldOf(self) is { } field)
                    dom.SetFieldText(field, text);
                return JsValue.Undefined;
            }
        );
        Getter(p, "defaultValue", static (_, self, _) => TextContent(ElementThis(self)), SetText);
    }

    private void AddSelect(JsObject p)
    {
        AddFormMember(p);
        ReflectBoolean(p, "multiple");
        ReflectBoolean(p, "required");
        Getter(
            p,
            "size",
            static (_, self, _) => ReplacedLayout.SizeAttribute(ElementThis(self), "size", 0),
            static (realm, self, arguments) => SetUnsigned(realm, ElementThis(self), "size", arguments, 0)
        );
        p.Add(Realm.SymbolIterator, Realm.ArrayValues, PropertyFlags.Hidden);
        FieldType(p, static (_, e) => e.HasAttribute("multiple") ? "select-multiple" : "select-one");
        Getter(
            p,
            "value",
            static (realm, self, _) => Of(realm).FieldOf(self)?.Value ?? "",
            static (realm, self, arguments) =>
            {
                string value = Text(realm, Argument(arguments, 0));
                DomBindings dom = Of(realm);
                if (dom.FieldOf(self) is not { } field)
                    return JsValue.Undefined;
                Heap.Step(field.OptionElements.Count);
                dom.Choose(
                    field,
                    ((List<HtmlElement>)field.OptionElements).FindIndex(o => FormFieldState.OptionValue(o) == value)
                );
                return JsValue.Undefined;
            }
        );
        Getter(p, "selectedIndex", static (realm, self, _) => Of(realm).FieldOf(self)?.SelectedIndex ?? -1, SetSelectedIndex);
        Getter(p, "options", static (realm, self, _) => OptionsOf(ElementWrapper(self)).AsValue());
        Getter(
            p,
            "selectedOptions",
            static (_, self, _) =>
                ElementWrapper(self)
                    .List(
                        "selectedOptions",
                        static node =>
                            node.Dom.Collection(
                                node.Node,
                                select => node.Dom.SelectedOptions((HtmlElement)select),
                                () => node.Dom.Page.FieldOf((HtmlElement)node.Node)?.ChoiceVersion ?? 0
                            )
                    )
                    .AsValue()
        );
        AddLabels(p);
        Getter(
            p,
            "length",
            static (_, self, _) => OptionList(ElementThis(self)).Count,
            static (realm, self, arguments) => Of(realm).SetOptionCount(ElementThis(self), arguments)
        );
        Method(
            p,
            "item",
            1,
            static (realm, self, arguments) =>
                OptionsOf(ElementWrapper(self)).Items is var items
                && Operations.ToUint32(Operations.ToNumber(realm, Argument(arguments, 0))) is var index
                && index < items.Count
                    ? Of(realm).Wrap(items[(int)index])
                    : JsValue.Null
        );
        Method(
            p,
            "namedItem",
            1,
            static (realm, self, arguments) =>
                OptionsOf(ElementWrapper(self)).Named(Text(realm, Argument(arguments, 0))) ?? JsValue.Null
        );
        AddOptionEditing(p, static self => ElementThis(self), "HTMLSelectElement");
        AddOptionsCollection();
    }

    // Chrome makes no more options than this for an index or a length.
    private const int MaxOptions = 100_000;

    private JsObject _optionsPrototype = null!;

    private void AddOptionsCollection()
    {
        JsObject p = _optionsPrototype = new JsObject(CollectionPrototype);
        Interface("HTMLOptionsCollection", p, (JsObject)CollectionPrototype.Get("constructor").ObjectOrNull!, null);
        Getter(
            p,
            "length",
            static (_, self, _) => ListThis(self).Items.Count,
            static (realm, self, arguments) => Of(realm).SetOptionCount(SelectOf(self), arguments)
        );
        Getter(
            p,
            "selectedIndex",
            static (realm, self, _) => Of(realm).Page.FieldOf(SelectOf(self))?.SelectedIndex ?? -1,
            static (realm, self, arguments) => SetSelectedIndex(realm, Of(realm).Wrap(SelectOf(self)), arguments)
        );
        AddOptionEditing(p, SelectOf, "HTMLOptionsCollection");
    }

    private static HtmlElement SelectOf(JsValue options) =>
        ListThis(options).Root is HtmlElement { LocalName: "select" } select
            ? select
            : throw JsException.Type("Illegal invocation");

    internal static DomList OptionsOf(DomNode select) =>
        select.List(
            "options",
            static node =>
                DomList.Collection(
                    node.Dom._optionsPrototype,
                    node.Dom,
                    node.Node,
                    OptionList,
                    () => node.Dom.ElementVersion,
                    put: (index, value) => node.Dom.PutOption((HtmlElement)node.Node, index, value)
                )
        );

    private List<HtmlNode> SelectedOptions(HtmlElement select) =>
        Page.FieldOf(select) is { } field ? [.. field.OptionElements.Where(OptionState.IsSelected)] : [];

    // add() and remove(), which a select and its options collection share.
    private void AddOptionEditing(JsObject p, Func<JsValue, HtmlElement> selectOf, string type)
    {
        Method(
            p,
            "add",
            1,
            (realm, self, arguments) =>
            {
                HtmlElement select = selectOf(self);
                RequireArguments(arguments, 1, "add", type);
                if ((arguments[0].ObjectOrNull as DomNode)?.Node is not HtmlElement { LocalName: "option" or "optgroup" } added)
                    throw JsException.Type(
                        $"Failed to execute 'add' on '{type}': The provided value is not of type '(HTMLOptGroupElement or HTMLOptionElement)'."
                    );
                DomBindings dom = Of(realm);
                JsValue before = Argument(arguments, 1);
                HtmlNode? next = null;
                if ((before.ObjectOrNull as DomNode)?.Node is HtmlElement given)
                {
                    next = given;
                    if (!IsUnder(given, select))
                        throw dom.Error(
                            "NotFoundError",
                            "add",
                            type,
                            "The node before which the new node is to be inserted is not a child of this node."
                        );
                }
                else if (!before.IsNull && !before.IsUndefined)
                {
                    int index = Operations.ToInt32(Operations.ToNumber(realm, before));
                    List<HtmlNode> options = OptionList(select);
                    next = index >= 0 && index < options.Count ? options[index] : null;
                }
                if (!ReferenceEquals(next, added))
                    dom.Insert(next?.ParentNode ?? select, added, next, "add", type);
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "remove",
            0,
            (realm, self, arguments) =>
            {
                HtmlElement select = selectOf(self);
                // Without an index a select's remove() is every element's.
                if (arguments.Length == 0 && type == "HTMLSelectElement")
                    select.ParentNode?.RemoveChild(select);
                else
                {
                    int index = Operations.ToInt32(Operations.ToNumber(realm, Argument(arguments, 0)));
                    List<HtmlNode> options = OptionList(select);
                    if (index >= 0 && index < options.Count)
                        options[index].ParentNode!.RemoveChild(options[index]);
                }
                return JsValue.Undefined;
            }
        );
    }

    private static bool IsUnder(HtmlNode node, HtmlNode ancestor)
    {
        for (HtmlNode? n = node.ParentNode; n is not null; n = n.ParentNode)
        {
            Heap.Step();
            if (ReferenceEquals(n, ancestor))
                return true;
        }
        return false;
    }

    // options[index] = option: replaces the one there, or puts it at the end after as many empty ones as it takes.
    private void PutOption(HtmlElement select, uint index, JsValue value)
    {
        List<HtmlNode> options = OptionList(select);
        if (value.IsNull || value.IsUndefined)
        {
            if (index < options.Count)
                options[(int)index].ParentNode!.RemoveChild(options[(int)index]);
            return;
        }
        if ((value.ObjectOrNull as DomNode)?.Node is not HtmlElement { LocalName: "option" } option)
            throw JsException.Type(
                $"Failed to set an indexed property [{index}] on 'HTMLOptionsCollection': parameter 2 is not of type 'HTMLOptionElement'."
            );
        if (index < options.Count)
        {
            Replace(options[(int)index].ParentNode!, options[(int)index], option, "replaceChild");
            return;
        }
        if (index >= MaxOptions)
            return;
        AddOptions(select, (int)index - options.Count);
        select.AppendChild(option);
    }

    private JsValue SetOptionCount(HtmlElement select, ReadOnlySpan<JsValue> arguments)
    {
        uint count = Operations.ToUint32(Operations.ToNumber(Realm, Argument(arguments, 0)));
        List<HtmlNode> options = OptionList(select);
        if (count > options.Count && count <= MaxOptions)
            AddOptions(select, (int)count - options.Count);
        for (int i = (int)Math.Min(count, options.Count); i < options.Count; i++)
        {
            Heap.Step();
            options[i].ParentNode?.RemoveChild(options[i]);
        }
        return JsValue.Undefined;
    }

    private void AddOptions(HtmlElement select, int count)
    {
        for (int i = 0; i < count; i++)
        {
            Heap.Step();
            HtmlElement option = Document.CreateElement("option");
            Heap.Allocate(SizeOf(option));
            select.AppendChild(option);
        }
    }

    private static JsValue SetSelectedIndex(Realm realm, JsValue self, ReadOnlySpan<JsValue> arguments)
    {
        int index = Operations.ToInt32(Operations.ToNumber(realm, Argument(arguments, 0)));
        DomBindings dom = Of(realm);
        if (dom.FieldOf(self) is { } field)
            dom.Choose(field, index >= 0 && index < field.OptionElements.Count ? index : -1);
        return JsValue.Undefined;
    }

    private static List<HtmlNode> OptionList(HtmlNode select)
    {
        var options = new List<HtmlNode>();
        foreach (HtmlElement option in OptionState.OptionsOf((HtmlElement)select))
        {
            Heap.Step();
            options.Add(option);
        }
        return options;
    }

    private void Choose(FormFieldState field, int index) => Chosen(field, field.Choose(index));

    private void Chosen(FormFieldState field, bool changed)
    {
        if (!changed)
            return;
        Page.Styles.CheckedStateChanged(field.Element);
        Page.FieldSet(field);
    }

    private void AddOption(JsObject p)
    {
        ReflectBoolean(p, "disabled");
        ReflectBoolean(p, "defaultSelected", "selected");
        Getter(
            p,
            "value",
            static (_, self, _) => FormFieldState.OptionValue(ElementThis(self)),
            static (realm, self, arguments) =>
            {
                SetAttribute(ElementThis(self), "value", Text(realm, Argument(arguments, 0)));
                return JsValue.Undefined;
            }
        );
        Getter(p, "text", static (_, self, _) => string.Join(' ', Words(TextContent(ElementThis(self)).ToString())), SetText);
        Getter(
            p,
            "label",
            static (_, self, _) =>
                ElementThis(self).GetAttributeValue("label") is { Length: > 0 } label
                    ? label
                    : string.Join(' ', Words(TextContent(ElementThis(self)).ToString())),
            static (realm, self, arguments) =>
            {
                SetAttribute(ElementThis(self), "label", Text(realm, Argument(arguments, 0)));
                return JsValue.Undefined;
            }
        );
        Getter(p, "index", static (realm, self, _) => Math.Max(0, Of(realm).OptionAt(self).Index));
        Getter(p, "form", static (realm, self, _) => Of(realm).Wrap(FormOf(ElementThis(self))));
        Getter(
            p,
            "selected",
            static (realm, self, _) =>
            {
                Of(realm).SelectFieldOf(ElementThis(self));
                return OptionState.IsSelected(ElementThis(self));
            },
            static (realm, self, arguments) =>
            {
                HtmlElement option = ElementThis(self);
                bool selected = Operations.ToBoolean(Argument(arguments, 0));
                DomBindings dom = Of(realm);
                if (dom.SelectFieldOf(option) is not { } field)
                    OptionState.Set(option, selected);
                else if (field.SetSelected(option, selected))
                    dom.Chosen(field, true);
                else
                    return JsValue.Undefined;
                OptionState.MarkDirty(option);
                return JsValue.Undefined;
            }
        );
        Constructor(
            p,
            "Option",
            "option",
            static (realm, arguments, element) =>
            {
                DomBindings dom = Of(realm);
                if (Argument(arguments, 0) is { IsUndefined: false } text)
                    dom.SetContent(element, Text(realm, text));
                if (Argument(arguments, 1) is { IsUndefined: false } value)
                    SetAttribute(element, "value", Text(realm, value));
                if (Operations.ToBoolean(Argument(arguments, 2)))
                    SetAttribute(element, "selected", "");
                OptionState.Set(element, Operations.ToBoolean(Argument(arguments, 3)));
            }
        );
    }

    private delegate void Fill(Realm realm, ReadOnlySpan<JsValue> arguments, HtmlElement element);

    // A constructor beside the interface's own that makes an element from its arguments: Image and Option.
    private void Constructor(JsObject prototype, string name, string tag, Fill fill)
    {
        var constructor = new NativeFunction(
            Realm,
            name,
            0,
            (_, _, _) =>
                throw JsException.Type(
                    $"Failed to construct '{name}': Please use the 'new' operator, this DOM object constructor cannot be called as a function."
                ),
            (realm, arguments, newTarget) =>
            {
                HtmlElement element = Of(realm).Document.CreateElement(tag);
                Heap.Allocate(SizeOf(element));
                fill(realm, arguments, element);
                return Of(realm).Wrap(element);
            }
        );
        constructor.Add("prototype", prototype.AsValue(), PropertyFlags.None);
        Realm.GlobalObject.Add(name, constructor.AsValue(), PropertyFlags.Hidden);
    }

    // An option's select and its place there; no field for an option outside a select.
    private (FormFieldState? Field, int Index) OptionAt(JsValue self)
    {
        HtmlElement option = ElementThis(self);
        if (SelectOptions.SelectOf(option) is not { } select || FieldOf(Wrap(select)) is not { } field)
            return (null, -1);
        Heap.Step(field.OptionElements.Count);
        int index = ((List<HtmlElement>)field.OptionElements).IndexOf(option);
        return index < 0 ? (null, -1) : (field, index);
    }

    private void AddForm(JsObject p)
    {
        ReflectBoolean(p, "noValidate", "novalidate");
        AddValidityChecks(p);
        Reflect(p, "name");
        Reflect(p, "target");
        Reflect(p, "acceptCharset", "accept-charset");
        ActionMember(p, "action");
        ChoiceMember(p, "method", "method", FormMethods, isOnForm: true);
        ChoiceMember(p, "enctype", "enctype", FormEncodings, isOnForm: true);
        ChoiceMember(p, "encoding", "enctype", FormEncodings, isOnForm: true);
        AddControlLists();
        p.Add(Realm.SymbolIterator, Realm.ArrayValues, PropertyFlags.Hidden);
        Getter(p, "elements", static (realm, self, _) => ControlsOf(ElementWrapper(self)).AsValue());
        Getter(p, "length", static (realm, self, _) => ControlsOf(ElementWrapper(self)).Items.Count);
        Method(
            p,
            "reset",
            0,
            static (realm, self, _) =>
            {
                Of(realm).Page.Reset(ElementThis(self));
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "submit",
            0,
            static (realm, self, _) =>
            {
                Of(realm).Page.SubmitAtOnce(ElementThis(self));
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "requestSubmit",
            0,
            static (realm, self, arguments) =>
            {
                DomBindings dom = Of(realm);
                HtmlElement form = ElementThis(self);
                JsValue by = Argument(arguments, 0);
                dom.Page.Submit(form, dom.SubmitterOf(form, by, 1, "execute 'requestSubmit' on 'HTMLFormElement'"));
                return JsValue.Undefined;
            }
        );
    }

    // The first of each is what a form does whose attribute says none of them.
    private static readonly string[] FormMethods = ["get", "post", "dialog"];
    private static readonly string[] FormEncodings = ["application/x-www-form-urlencoded", "multipart/form-data", "text/plain"];

    // What a button says in place of the form it submits.
    private void AddFormOverrides(JsObject p)
    {
        ReflectBoolean(p, "formNoValidate", "formnovalidate");
        Reflect(p, "formTarget");
        ActionMember(p, "formAction");
        ChoiceMember(p, "formMethod", "formmethod", FormMethods, isOnForm: false);
        ChoiceMember(p, "formEnctype", "formenctype", FormEncodings, isOnForm: false);
    }

    // Where a form goes, in full: without the attribute to the page itself.
    private void ActionMember(JsObject p, string name) =>
        Getter(
            p,
            name,
            (realm, self, _) => Of(realm).Absolute(ElementThis(self).GetAttributeValue(name.ToLowerInvariant()) ?? ""),
            (realm, self, arguments) =>
            {
                SetAttribute(ElementThis(self), name.ToLowerInvariant(), Text(realm, Argument(arguments, 0)));
                return JsValue.Undefined;
            }
        );

    // An attribute that reads as one of a few words, and as none where only a button without it leaves that to its form.
    private void ChoiceMember(JsObject p, string name, string attribute, string[] choices, bool isOnForm) =>
        Getter(
            p,
            name,
            (_, self, _) =>
                ElementThis(self).GetAttributeValue(attribute) is { } value
                    ? Array.Find(choices, choice => choice.Equals(value, StringComparison.OrdinalIgnoreCase)) ?? choices[0]
                : isOnForm ? choices[0]
                : "",
            (realm, self, arguments) =>
            {
                SetAttribute(ElementThis(self), attribute, Text(realm, Argument(arguments, 0)));
                return JsValue.Undefined;
            }
        );

    private JsObject _controlsPrototype = null!;
    private JsObject _radioListPrototype = null!;

    // A form's controls by name, and the list several of one name are found as.
    private void AddControlLists()
    {
        _controlsPrototype = new JsObject(CollectionPrototype);
        Interface(
            "HTMLFormControlsCollection",
            _controlsPrototype,
            (JsObject)CollectionPrototype.Get("constructor").ObjectOrNull!,
            null
        );
        JsObject p = _radioListPrototype = new JsObject(NodeListPrototype);
        Interface("RadioNodeList", p, (JsObject)NodeListPrototype.Get("constructor").ObjectOrNull!, null);
        Getter(
            p,
            "value",
            static (realm, self, _) =>
            {
                DomBindings dom = Of(realm);
                foreach (HtmlElement radio in Radios(self))
                    if (dom.Page.FieldOf(radio) is { IsChecked: true } field)
                        return field.Value;
                return "";
            },
            static (realm, self, arguments) =>
            {
                DomBindings dom = Of(realm);
                string value = Text(realm, Argument(arguments, 0));
                foreach (HtmlElement radio in Radios(self))
                    if (dom.Page.FieldOf(radio) is { } field && field.Value == value)
                    {
                        dom.Page.SetChecked(field, true);
                        break;
                    }
                return JsValue.Undefined;
            }
        );
    }

    private static IEnumerable<HtmlElement> Radios(JsValue list)
    {
        foreach (HtmlNode node in ListThis(list).Items)
        {
            Heap.Step();
            if (node is HtmlElement { LocalName: "input" } input && InputType(input) == "radio")
                yield return input;
        }
    }

    internal static DomList ControlsOf(DomNode form) =>
        form.List(
            "elements",
            static node =>
                DomList.Collection(
                    node.Dom._controlsPrototype,
                    node.Dom,
                    node.Dom.Document,
                    _ => Controls((HtmlElement)node.Node),
                    () => node.Dom.NameVersion,
                    group: name =>
                        DomList.Live(
                            node.Dom._radioListPrototype,
                            node.Dom,
                            node.Node,
                            form =>
                                Controls((HtmlElement)form)
                                    .FindAll(control =>
                                        ((HtmlElement)control).GetAttributeValue("id") == name
                                        || ((HtmlElement)control).GetAttributeValue("name") == name
                                    ),
                            () => node.Dom.NameVersion
                        )
                )
        );

    // What a form's wrapper has under a name: a control or several, or else an image; null for the form's own member.
    internal JsValue? NamedIn(DomNode form, in PropertyKey key)
    {
        if (!MayHideMember(key.Name) && form.Prototype?.HasProperty(key) == true)
            return null;
        string name = key.Name;
        if ((ControlsOf(form).Named(name) ?? ImagesOf(form).Named(name)) is not { } named)
            return PastNamed(form, name);
        if ((named.ObjectOrNull as DomNode)?.Node is HtmlElement one)
        {
            form.PastNames ??= new Dictionary<string, HtmlElement>(StringComparer.Ordinal);
            if (!form.PastNames.ContainsKey(name))
                Heap.Allocate(Heap.ObjectBytes + Heap.StringBytes(name.Length));
            form.PastNames[name] = one;
        }
        return named;
    }

    private static DomList ImagesOf(DomNode form) =>
        form.List(
            "images",
            static node =>
                node.Dom.Collection(
                    node.Dom.Document,
                    root => Collect(root, e => e.LocalName == "img" && ReferenceEquals(FormOf(e), node.Node)),
                    () => node.Dom.NameVersion
                )
        );

    // An element that had the name when the form was last asked for it, until it leaves the form.
    private JsValue? PastNamed(DomNode form, string name)
    {
        if (form.PastNames?.TryGetValue(name, out HtmlElement? element) != true)
            return null;
        if (ReferenceEquals(FormOf(element!), form.Node))
            return Wrap(element);
        form.PastNames.Remove(name);
        return null;
    }

    internal static bool IsFormControl(HtmlElement e) => IsListed(e) && !FormControls.IsImageButton(e);

    internal static List<HtmlNode> Controls(HtmlElement form) =>
        [.. Elements(RootOf(form)).Where(IsFormControl).Where(e => ReferenceEquals(FormOf(e), form))];

    private void AddAnchor(JsObject p)
    {
        Address(p, "href");
        Reflect(p, "target");
        Reflect(p, "rel");
        AddRelList(p);
        Reflect(p, "download");
        AddLinkAddress(p);
        Getter(p, "text", static (_, self, _) => TextContent(ElementThis(self)), SetText);
    }

    // An attribute that reads as the whole address it names.
    private void Address(JsObject p, string name) =>
        Getter(
            p,
            name,
            (realm, self, _) => ElementThis(self).GetAttributeValue(name) is { } value ? Of(realm).Absolute(value) : "",
            (realm, self, arguments) =>
            {
                HtmlElement element = ElementThis(self);
                SetAttribute(element, name, CheckedProperty(realm, element, name, Argument(arguments, 0)));
                return JsValue.Undefined;
            }
        );

    // The parts of a link's address, as the URL standard names them; all empty for a link to nowhere.
    private void AddLinkAddress(JsObject p)
    {
        Method(
            p,
            "toString",
            0,
            static (realm, self, _) => ElementThis(self).GetAttributeValue("href") is { } href ? Of(realm).Absolute(href) : ""
        );
        Getter(p, "origin", static (realm, self, _) => Of(realm).AddressOf(ElementThis(self))?.Origin ?? "");
        AddAddressParts(
            p,
            static (realm, self) => Of(realm).AddressOf(ElementThis(self)),
            static (realm, self, part, value) =>
            {
                HtmlElement element = ElementThis(self);
                if (Of(realm).AddressOf(element)?.With(part, value) is { } changed)
                    SetAttribute(element, "href", changed.ToString());
            }
        );
    }

    // The members for an address's parts, of a link or of a URL.
    private void AddAddressParts(
        JsObject p,
        Func<Realm, JsValue, WebAddress?> addressOf,
        Action<Realm, JsValue, string, string> set
    )
    {
        Part("protocol", static address => address.Scheme + ":", none: ":");
        Part("username", static address => address.Username);
        Part("password", static address => address.Password);
        Part("host", static address => address.Host);
        Part("hostname", static address => address.Hostname ?? "");
        Part("port", static address => address.Port?.ToString(CultureInfo.InvariantCulture) ?? "");
        Part("pathname", static address => address.Path);
        Part("search", static address => address.Query is { Length: > 0 } query ? "?" + query : "");
        Part("hash", static address => address.Fragment is { Length: > 0 } fragment ? "#" + fragment : "");

        void Part(string name, Func<WebAddress, string> read, string none = "") =>
            Getter(
                p,
                name,
                (realm, self, _) => addressOf(realm, self) is { } address ? read(address) : none,
                (realm, self, arguments) =>
                {
                    string value = Text(realm, Argument(arguments, 0));
                    Heap.StepText(value.Length);
                    set(realm, self, name, value);
                    return JsValue.Undefined;
                }
            );
    }

    private WebAddress? AddressOf(HtmlElement link) => link.GetAttributeValue("href") is { } href ? ReadAddress(href) : null;

    private WebAddress? ReadAddress(string text)
    {
        Heap.StepText(text.Length);
        Heap.Allocate(Heap.StringBytes(text.Length));
        return WebAddress.Parse(text, Page.Identity.BaseAddress);
    }

    // An address in full; one that is none is as it is written.
    private string Absolute(string reference)
    {
        if (WebAddress.IsPlainData(reference))
            return reference;
        string address = ReadAddress(reference)?.ToString() ?? reference;
        Heap.Allocate(Heap.StringBytes(address.Length));
        return address;
    }

    // Its own address starts from the page's, not from itself.
    private void AddBase(JsObject p)
    {
        Getter(
            p,
            "href",
            static (realm, self, _) =>
            {
                PageIdentity page = Of(realm).Page.Identity;
                string href = ElementThis(self).GetAttributeValue("href") ?? "";
                Heap.StepText(href.Length);
                string address = WebAddress.Parse(href, page.Own)?.ToString() ?? href;
                Heap.Allocate(Heap.StringBytes(address.Length));
                return address;
            },
            static (realm, self, arguments) =>
            {
                SetAttribute(ElementThis(self), "href", Text(realm, Argument(arguments, 0)));
                return JsValue.Undefined;
            }
        );
        Reflect(p, "target");
    }

    private void AddLink(JsObject p)
    {
        Address(p, "href");
        foreach (string name in new[] { "rel", "media", "type" })
            Reflect(p, name);
        Getter(
            p,
            "as",
            static (_, self, _) => StyleEngine.PreloadKind(ElementThis(self)),
            static (realm, self, arguments) =>
            {
                HtmlElement link = ElementThis(self);
                SetAttribute(link, "as", Text(realm, Argument(arguments, 0)));
                return JsValue.Undefined;
            }
        );
        ReflectBoolean(p, "disabled");
        AddRequestMembers(p);
        AddRelList(p);
    }

    private void AddRelList(JsObject p) =>
        Getter(
            p,
            "relList",
            static (realm, self, _) =>
            {
                DomNode node = ElementWrapper(self);
                return (node.RelList ??= new DomTokens(Of(realm)._tokenListPrototype, (HtmlElement)node.Node, "rel")).AsValue();
            },
            static (realm, self, arguments) =>
            {
                SetAttribute(ElementThis(self), "rel", Text(realm, Argument(arguments, 0)));
                return JsValue.Undefined;
            }
        );

    // How a script's or a link's file is asked for.
    private void AddRequestMembers(JsObject p)
    {
        Reflect(p, "integrity");
        ReflectReferrerPolicy(p);
        ReflectCrossOrigin(p);
        ReflectFetchPriority(p);
    }

    private void ReflectReferrerPolicy(JsObject p) =>
        Getter(
            p,
            "referrerPolicy",
            static (_, self, _) =>
                ElementThis(self).GetAttributeValue("referrerpolicy")?.ToLowerInvariant() is { } policy
                && NetworkReferrerPolicies.Of(policy) is not null
                    ? policy
                    : "",
            static (realm, self, arguments) =>
            {
                SetAttribute(ElementThis(self), "referrerpolicy", Text(realm, Argument(arguments, 0)));
                return JsValue.Undefined;
            }
        );

    private void ReflectCrossOrigin(JsObject p) =>
        Getter(
            p,
            "crossOrigin",
            static (_, self, _) =>
                ElementThis(self).GetAttributeValue("crossorigin") is not { } value ? JsValue.Null
                : value.Equals("use-credentials", StringComparison.OrdinalIgnoreCase) ? "use-credentials"
                : "anonymous",
            static (realm, self, arguments) =>
            {
                HtmlElement element = ElementThis(self);
                if (Argument(arguments, 0) is { IsNull: false } value)
                    SetAttribute(element, "crossorigin", Text(realm, value));
                else
                    RemoveAttribute(element, "crossorigin");
                return JsValue.Undefined;
            }
        );

    private void ReflectFetchPriority(JsObject p) =>
        Getter(
            p,
            "fetchPriority",
            static (_, self, _) =>
                ElementThis(self).GetAttributeValue("fetchpriority")?.ToLowerInvariant() is ("high" or "low") and var priority
                    ? priority
                    : "auto",
            static (realm, self, arguments) =>
            {
                SetAttribute(ElementThis(self), "fetchpriority", Text(realm, Argument(arguments, 0)));
                return JsValue.Undefined;
            }
        );

    private void AddStyle(JsObject p)
    {
        Reflect(p, "media");
        Reflect(p, "type");
        Getter(
            p,
            "disabled",
            static (realm, self, _) => Of(realm).Page.Styles.IsDisabled(ElementThis(self)),
            static (realm, self, arguments) =>
            {
                HtmlElement style = ElementThis(self);
                IScriptPage page = Of(realm).Page;
                page.Styles.SetDisabled(style, Operations.ToBoolean(Argument(arguments, 0)));
                page.MarkupChanged(style, "disabled");
                return JsValue.Undefined;
            }
        );
    }

    private void AddScript(JsObject p)
    {
        Address(p, "src");
        Reflect(p, "type");
        Reflect(p, "charset");
        ReflectBoolean(p, "defer");
        ReflectBoolean(p, "noModule");
        Getter(
            p,
            "async",
            static (_, self, _) => ElementWrapper(self).ForcesAsync || ElementThis(self).HasAttribute("async"),
            static (realm, self, arguments) =>
            {
                ElementWrapper(self).ForcesAsync = false;
                SetFlag(ElementThis(self), "async", Operations.ToBoolean(Argument(arguments, 0)));
                return JsValue.Undefined;
            }
        );
        Getter(
            p,
            "text",
            static (_, self, _) => TextOf(ElementThis(self)),
            static (realm, self, arguments) =>
            {
                string text = CheckedCode(realm, ElementThis(self), Argument(arguments, 0), "text");
                Of(realm).SetContent(ElementThis(self), text);
                Of(realm).GaveCode(ElementThis(self), text);
                return JsValue.Undefined;
            }
        );
        AddRequestMembers(p);
        Method(
            (JsObject)p.Get("constructor").ObjectOrNull!,
            "supports",
            1,
            static (realm, _, arguments) =>
            {
                RequireArguments(arguments, 1, "supports", "HTMLScriptElement");
                return Text(realm, arguments[0]) is "classic" or "module" or "importmap";
            }
        );
    }

    private void AddImage(JsObject p)
    {
        Address(p, "src");
        foreach (string name in new[] { "alt", "loading", "decoding" })
            Reflect(p, name);
        // Scripts that find these leave src out, which a page without a network shows alone.
        if (Page.Identity.HasNetwork)
        {
            foreach (string name in new[] { "srcset", "sizes" })
                Reflect(p, name);
            Getter(
                p,
                "currentSrc",
                static (realm, self, _) =>
                    Of(realm).Page.Images.SourceOf(ElementThis(self)) is { Length: > 0 } source
                        ? Of(realm).Page.Images.MovedAddressOf(ElementThis(self)) ?? Of(realm).Absolute(source)
                        : ""
            );
        }
        ImageSide(p, "width", static size => size.Width);
        ImageSide(p, "height", static size => size.Height);
        Getter(
            p,
            "naturalWidth",
            static (realm, self, _) => Math.Round(Of(realm).Page.Images.SizeOf(ElementThis(self))?.Width ?? 0)
        );
        Getter(
            p,
            "naturalHeight",
            static (realm, self, _) => Math.Round(Of(realm).Page.Images.SizeOf(ElementThis(self))?.Height ?? 0)
        );
        Getter(p, "complete", static (realm, self, _) => Of(realm).Page.Images.IsComplete(ElementThis(self)));
        Constructor(
            p,
            "Image",
            "img",
            static (realm, arguments, element) =>
            {
                if (arguments.Length > 0)
                    SetAttribute(element, "width", Position(realm, arguments, 0).ToString(CultureInfo.InvariantCulture));
                if (arguments.Length > 1)
                    SetAttribute(element, "height", Position(realm, arguments, 1).ToString(CultureInfo.InvariantCulture));
            }
        );
    }

    // The drawn size of an image with a box, else its attribute's or its natural one.
    private void ImageSide(JsObject p, string name, Func<(float Width, float Height), float> side) =>
        Getter(
            p,
            name,
            (realm, self, _) =>
            {
                HtmlElement element = ElementThis(self);
                DomBindings dom = Of(realm);
                if (element.LocalName == "input" && InputType(element) != "image")
                    return 0;
                if (dom.Page.Layout() is { } layout && layout.BoxOf(element) is { } box)
                    return Math.Round(
                        // The alternative text of an image that is not shown is laid out as inline text.
                        box.Kind == Darkraise.Layout.BoxKind.Inline
                        && layout.UntransformedBox(element) is { } text
                            ? side((text.Width, text.Height))
                            : side((box.ContentWidth, box.ContentHeight))
                    );
                if (int.TryParse(element.GetAttributeValue(name), NumberStyles.None, CultureInfo.InvariantCulture, out int given))
                    return given;
                return dom.Page.Images.SizeOf(element) is { } size ? Math.Round(side((size.Width, size.Height))) : 0;
            },
            (realm, self, arguments) =>
            {
                HtmlElement element = ElementThis(self);
                SetAttribute(element, name, Position(realm, arguments, 0).ToString(CultureInfo.InvariantCulture));
                return JsValue.Undefined;
            }
        );

    private void AddDialog(JsObject p)
    {
        ReflectBoolean(p, "open");
        Getter(
            p,
            "returnValue",
            static (_, self, _) => ElementWrapper(self).ReturnValue,
            static (realm, self, arguments) =>
            {
                ElementWrapper(self).ReturnValue = Text(realm, Argument(arguments, 0));
                return JsValue.Undefined;
            }
        );
        Method(p, "show", 0, static (realm, self, _) => Of(realm).ShowDialog(self, modal: false));
        Method(p, "showModal", 0, static (realm, self, _) => Of(realm).ShowDialog(self, modal: true));
        Method(
            p,
            "close",
            0,
            static (realm, self, arguments) =>
            {
                JsValue value = Argument(arguments, 0);
                Of(realm).Page.CloseDialog(ElementThis(self), value.IsUndefined ? null : Text(realm, value));
                return JsValue.Undefined;
            }
        );
    }

    private JsValue ShowDialog(JsValue self, bool modal)
    {
        HtmlElement dialog = ElementThis(self);
        string method = modal ? "showModal" : "show";
        if (dialog.HasAttribute("open"))
            return Page.IsModal(dialog) == modal
                ? JsValue.Undefined
                : throw Error(
                    "InvalidStateError",
                    method,
                    "HTMLDialogElement",
                    modal
                        ? "The dialog is already open as a non-modal dialog, and therefore cannot be opened as a modal dialog."
                        : "The dialog is already open as a modal dialog, and therefore cannot be opened as a non-modal dialog."
                );
        if (modal && Page.IsPopoverOpen(dialog))
            throw Error(
                "InvalidStateError",
                method,
                "HTMLDialogElement",
                "The dialog is already open as a Popover, and therefore cannot be opened as a modal dialog."
            );
        if (modal && !IsInPage(dialog))
            throw Error("InvalidStateError", method, "HTMLDialogElement", "The element is not in a Document.");
        Page.ShowDialog(dialog, modal);
        return JsValue.Undefined;
    }
}
