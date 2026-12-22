using System.Globalization;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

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
        Interface(name, prototype, (JsObject)HtmlElementPrototype.Get("constructor").ObjectOrNull!, null);
        foreach (string tag in tags)
            _elementPrototypes[tag] = prototype;
        _tagsOf[prototype] = tags;
        return prototype;
    }

    private void AddElementTypes()
    {
        AddInput(ElementType("HTMLInputElement", "input"));
        AddTextArea(ElementType("HTMLTextAreaElement", "textarea"));
        AddSelect(ElementType("HTMLSelectElement", "select"));
        AddOption(ElementType("HTMLOptionElement", "option"));
        JsObject button = ElementType("HTMLButtonElement", "button");
        AddFormMember(button);
        Reflect(button, "value");
        FieldType(button, static (_, e) => ButtonType(e));
        JsObject fieldset = ElementType("HTMLFieldSetElement", "fieldset");
        ReflectBoolean(fieldset, "disabled");
        ReflectBoolean(ElementType("HTMLOptGroupElement", "optgroup"), "disabled");
        JsObject label = ElementType("HTMLLabelElement", "label");
        Reflect(label, "htmlFor", "for");
        AddForm(ElementType("HTMLFormElement", "form"));
        AddAnchor(ElementType("HTMLAnchorElement", "a"));
        AddImage(ElementType("HTMLImageElement", "img"));
        AddLink(ElementType("HTMLLinkElement", "link"));
        AddStyle(ElementType("HTMLStyleElement", "style"));
        AddScript(ElementType("HTMLScriptElement", "script"));
        JsObject template = ElementType("HTMLTemplateElement", "template");
        Getter(template, "content", static (realm, self, _) => Of(realm).Wrap(ElementThis(self).TemplateContent));
        ReflectBoolean(ElementType("HTMLDetailsElement", "details"), "open");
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
        if (
            element.LocalName
            is not ("button" or "fieldset" or "input" or "object" or "output" or "select" or "textarea" or "img" or "option")
        )
            return null;
        if (element.GetAttributeValue("form") is { } id && RootOf(element) is HtmlDocument document)
            return Elements(document).FirstOrDefault(e => e.GetAttributeValue("id") == id) is { LocalName: "form" } named
                ? named
                : null;
        for (HtmlElement? e = element.ParentElement; e is not null; e = e.ParentElement)
        {
            Heap.Step();
            if (e.LocalName == "form")
                return e;
        }
        return null;
    }

    // What every form control has.
    private void AddFormMember(JsObject p)
    {
        Reflect(p, "name");
        ReflectBoolean(p, "disabled");
        ReflectBoolean(p, "autofocus");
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

    private void AddInput(JsObject p)
    {
        AddFormMember(p);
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
        foreach (string name in new[] { "min", "max", "step", "alt", "accept" })
            Reflect(p, name);
        Getter(
            p,
            "valueAsNumber",
            static (realm, self, _) =>
                InputType(ElementThis(self)) is "number" or "range" && FloatOf(Of(realm).InputValue(self)) is { } number
                    ? number
                    : double.NaN,
            static (realm, self, arguments) =>
            {
                HtmlElement element = ElementThis(self);
                double number = Operations.ToNumber(realm, Argument(arguments, 0));
                if (InputType(element) is not ("number" or "range"))
                    throw realm.DomException(
                        "InvalidStateError",
                        "Failed to set the 'valueAsNumber' property on 'HTMLInputElement': This input element does not support Number values."
                    );
                string text = double.IsNaN(number) ? "" : Operations.ToString(realm, number);
                return SetInputValue(realm, self, [text]);
            }
        );
    }

    // HTML's rules for a valid floating-point number, which .NET's parser is wider than.
    private static double? FloatOf(string text) =>
        text.Length > 0
        && (char.IsAsciiDigit(text[0]) || text[0] is '-' or '.')
        && char.IsAsciiDigit(text[^1])
        && double.TryParse(
            text,
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
            CultureInfo.InvariantCulture,
            out double value
        )
        && double.IsFinite(value)
            ? value
            : null;

    private string InputValue(JsValue self) =>
        FieldOf(self) is { IsCheckable: false } field ? field.Value
        : ElementThis(self).GetAttributeValue("value") is { } value ? value
        : InputType(ElementThis(self)) is "checkbox" or "radio" ? "on"
        : "";

    private static JsValue SetInputValue(Realm realm, JsValue self, ReadOnlySpan<JsValue> arguments)
    {
        HtmlElement element = ElementThis(self);
        JsValue value = Argument(arguments, 0);
        string text = value.IsNull ? "" : Text(realm, value);
        DomBindings dom = Of(realm);
        if (dom.FieldOf(self) is not { IsCheckable: false } field)
        {
            SetAttribute(element, "value", text);
            return JsValue.Undefined;
        }
        if (field.Kind == FormFieldKind.Range)
            text = FormFieldState.Format(field.Snap(FloatOf(text) ?? (field.Minimum + field.Maximum) / 2));
        else
        {
            Heap.StepText(text.Length);
            text = FormFieldState.StripNewlines(text);
            if (InputType(element) == "number" && FloatOf(text) is null)
                text = "";
        }
        dom.SetFieldText(field, text);
        return JsValue.Undefined;
    }

    private void SetFieldText(FormFieldState field, string text)
    {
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
        ReflectBoolean(p, "readOnly");
        ReflectBoolean(p, "required");
        ReflectNumber(p, "maxLength", "maxlength", static _ => -1);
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
                if (dom.FieldOf(self) is { IsText: true } field)
                    dom.SetSelection(field, Position(realm, arguments, 0), Position(realm, arguments, 1));
                return JsValue.Undefined;
            }
        );
    }

    private static int Position(Realm realm, ReadOnlySpan<JsValue> arguments, int index) =>
        (int)Math.Clamp(Operations.ToIntegerOrInfinity(Operations.ToNumber(realm, Argument(arguments, index))), 0, int.MaxValue);

    private void SetSelection(FormFieldState field, int start, int end)
    {
        end = Math.Min(end, field.Value.Length);
        (field.SelectionStart, field.SelectionEnd) = (Math.Min(start, end), end);
        Page.FieldSet(field);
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
            (realm, self, _) => Of(realm).FieldOf(self) is { IsText: true } field ? read(field) : JsValue.Null,
            (realm, self, arguments) =>
            {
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
        FieldType(p, static (_, _) => "textarea");
        ReflectNumber(p, "rows", "rows", static _ => 2);
        ReflectNumber(p, "cols", "cols", static _ => 20);
        Getter(
            p,
            "value",
            static (realm, self, _) => Of(realm).FieldOf(self)?.Value ?? "",
            static (realm, self, arguments) =>
            {
                JsValue value = Argument(arguments, 0);
                string text = value.IsNull ? "" : Text(realm, value);
                Heap.StepText(text.Length);
                DomBindings dom = Of(realm);
                if (dom.FieldOf(self) is { } field)
                    dom.SetFieldText(field, text.ReplaceLineEndings("\n"));
                return JsValue.Undefined;
            }
        );
        Getter(
            p,
            "defaultValue",
            static (_, self, _) =>
                TextContent(ElementThis(self)).ToString() is var text && text.StartsWith('\n') ? text[1..] : text,
            SetTextContent
        );
    }

    private void AddSelect(JsObject p)
    {
        AddFormMember(p);
        ReflectBoolean(p, "multiple");
        ReflectBoolean(p, "required");
        ReflectNumber(p, "size", "size", static _ => 0);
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
                dom.Choose(field, field.OptionElements.ToList().FindIndex(o => FormFieldState.OptionValue(o) == value));
                return JsValue.Undefined;
            }
        );
        Getter(
            p,
            "selectedIndex",
            static (realm, self, _) => Of(realm).FieldOf(self)?.SelectedIndex ?? -1,
            static (realm, self, arguments) =>
            {
                int index = Operations.ToInt32(Operations.ToNumber(realm, Argument(arguments, 0)));
                DomBindings dom = Of(realm);
                if (dom.FieldOf(self) is { } field)
                    dom.Choose(field, index >= 0 && index < field.OptionElements.Count ? index : -1);
                return JsValue.Undefined;
            }
        );
        Getter(
            p,
            "options",
            static (realm, self, _) =>
            {
                DomBindings dom = Of(realm);
                DomNode node = ElementWrapper(self);
                return (node.Options ??= DomList.Live(dom.CollectionPrototype, dom, ElementThis(self), OptionList)).AsValue();
            }
        );
        Getter(p, "length", static (_, self, _) => OptionList(ElementThis(self)).Count);
    }

    private static List<HtmlNode> OptionList(HtmlNode select)
    {
        var options = new List<HtmlNode>();
        foreach (HtmlNode child in ChildList(select))
            if (child is HtmlElement { LocalName: "option" })
                options.Add(child);
            else if (child is HtmlElement { LocalName: "optgroup" })
                options.AddRange(ChildList(child).Where(option => option is HtmlElement { LocalName: "option" }));
        return options;
    }

    private void Choose(FormFieldState field, int index)
    {
        field.IsDirty = true;
        if (index == field.SelectedIndex)
            return;
        field.SelectedIndex = index;
        field.Value = index >= 0 ? FormFieldState.OptionValue(field.OptionElements[index]) : "";
        field.CommittedValue = field.Value;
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
        Getter(
            p,
            "text",
            static (_, self, _) => string.Join(' ', Words(TextContent(ElementThis(self)).ToString())),
            SetTextContent
        );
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
                Of(realm).OptionAt(self) is ({ } field, var index)
                    ? field.SelectedIndex == index
                    : ElementThis(self).HasAttribute("selected"),
            static (realm, self, arguments) =>
            {
                bool selected = Operations.ToBoolean(Argument(arguments, 0));
                DomBindings dom = Of(realm);
                if (dom.OptionAt(self) is not ({ } field, var index))
                    SetFlag(ElementThis(self), "selected", selected);
                else if (selected)
                    dom.Choose(field, index);
                else if (field.SelectedIndex == index)
                    // A drop-down always shows an option: its first enabled one.
                    dom.Choose(
                        field,
                        field.Kind == FormFieldKind.ListBox
                            ? -1
                            : field.OptionElements.ToList().FindIndex(o => !Css.Selectors.FormStates.IsDisabled(o))
                    );
                return JsValue.Undefined;
            }
        );
    }

    // An option's select and its place there; no field for an option outside a select.
    private (FormFieldState? Field, int Index) OptionAt(JsValue self)
    {
        HtmlElement option = ElementThis(self);
        HtmlElement? select = option.ParentElement is { LocalName: "optgroup" } group
            ? group.ParentElement
            : option.ParentElement;
        if (select is not { LocalName: "select" } || FieldOf(Wrap(select)) is not { } field)
            return (null, -1);
        Heap.Step(field.OptionElements.Count);
        int index = ((List<HtmlElement>)field.OptionElements).IndexOf(option);
        return index < 0 ? (null, -1) : (field, index);
    }

    // Forms are not sent (D11): submitting one is reported, unless a script takes its submit event.
    private void AddForm(JsObject p)
    {
        Reflect(p, "name");
        Reflect(p, "action");
        Reflect(p, "method");
        Getter(
            p,
            "elements",
            static (realm, self, _) =>
            {
                DomBindings dom = Of(realm);
                DomNode node = ElementWrapper(self);
                HtmlElement form = ElementThis(self);
                return (node.Options ??= DomList.Live(dom.CollectionPrototype, dom, dom.Document, _ => Controls(form))).AsValue();
            }
        );
        Getter(p, "length", static (realm, self, _) => Controls(ElementThis(self)).Count);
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
                Of(realm).Page.Report(PageIssueKind.Html, ReportClassification.FormNotSent);
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "requestSubmit",
            0,
            static (realm, self, arguments) =>
            {
                Of(realm).Page.Submit(ElementThis(self), (Argument(arguments, 0).ObjectOrNull as DomNode)?.Node as HtmlElement);
                return JsValue.Undefined;
            }
        );
    }

    internal static List<HtmlNode> Controls(HtmlElement form) =>
        [
            .. Elements(RootOf(form))
                .Where(e =>
                    e.LocalName is "button" or "fieldset" or "output" or "select" or "textarea"
                    || e.LocalName == "input" && InputType(e) != "image"
                )
                .Where(e => ReferenceEquals(FormOf(e), form)),
        ];

    private void AddAnchor(JsObject p)
    {
        Address(p, "href");
        Reflect(p, "target");
        Reflect(p, "rel");
        Getter(p, "text", static (_, self, _) => TextContent(ElementThis(self)), SetTextContent);
    }

    // An attribute that reads as the whole address it names.
    private void Address(JsObject p, string name) =>
        Getter(
            p,
            name,
            (realm, self, _) => ElementThis(self).GetAttributeValue(name) is { } value ? Of(realm).Absolute(value) : "",
            (realm, self, arguments) =>
            {
                SetAttribute(ElementThis(self), name, Text(realm, Argument(arguments, 0)));
                return JsValue.Undefined;
            }
        );

    private string Absolute(string reference)
    {
        string text = reference.Trim(AsciiWhitespace);
        if (text.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            return text;
        string address =
            AddressUri() is { } file && Uri.TryCreate(file, text, out Uri? resolved) ? resolved.AbsoluteUri
            : Uri.TryCreate(text, UriKind.Absolute, out Uri? absolute) ? absolute.AbsoluteUri
            : text;
        Heap.Allocate(Heap.StringBytes(address.Length));
        return address;
    }

    private void AddLink(JsObject p)
    {
        Address(p, "href");
        foreach (string name in new[] { "rel", "media", "type" })
            Reflect(p, name);
        ReflectBoolean(p, "disabled");
    }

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
        Getter(p, "text", static (_, self, _) => TextOf(ElementThis(self)), SetTextContent);
    }

    private void AddImage(JsObject p)
    {
        Address(p, "src");
        foreach (string name in new[] { "alt", "loading", "decoding" })
            Reflect(p, name);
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
        var image = new NativeFunction(
            Realm,
            "Image",
            0,
            static (_, _, _) =>
                throw JsException.Type(
                    "Failed to construct 'Image': Please use the 'new' operator, this DOM object constructor cannot be called as a function."
                ),
            static (realm, arguments, newTarget) =>
            {
                DomBindings dom = Of(realm);
                HtmlElement element = dom.Document.CreateElement("img");
                Heap.Allocate(SizeOf(element));
                if (arguments.Length > 0)
                    SetAttribute(element, "width", Position(realm, arguments, 0).ToString(CultureInfo.InvariantCulture));
                if (arguments.Length > 1)
                    SetAttribute(element, "height", Position(realm, arguments, 1).ToString(CultureInfo.InvariantCulture));
                return dom.Wrap(element);
            }
        );
        image.Add("prototype", p.AsValue(), PropertyFlags.None);
        Realm.GlobalObject.Add("Image", image.AsValue(), PropertyFlags.Hidden);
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
        if (modal && RootOf(dialog) is not HtmlDocument)
            throw Error("InvalidStateError", method, "HTMLDialogElement", "The element is not in a Document.");
        Page.ShowDialog(dialog, modal);
        return JsValue.Undefined;
    }
}
