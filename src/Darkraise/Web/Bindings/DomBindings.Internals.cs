using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

// What a custom element's class alone may do with it (HTML §4.13.7): its shadow root also when that is closed, its value and
// validity in a form, and the states that selectors tell of it.
internal sealed partial class DomBindings
{
    private JsObject _internalsPrototype = null!;
    private JsObject _stateSetPrototype = null!;

    private void AddInternals()
    {
        Method(
            HtmlElementPrototype,
            "attachInternals",
            0,
            static (realm, self, _) =>
            {
                HtmlElement element = ElementThis(self);
                DomBindings dom = Of(realm);
                if (dom.DefinitionFor(element) is not { IsAutonomous: true } definition)
                    throw Refused("Unable to attach ElementInternals to non-custom elements.");
                if (definition.DisablesInternals)
                    throw Refused("ElementInternals is disabled by disabledFeature static field.");
                DomNode wrapper = ElementWrapper(self);
                if (wrapper.Internals is not null)
                    throw Refused("ElementInternals for the specified element was already attached.");
                if (element.CustomState is not (CustomElementState.Custom or CustomElementState.Upgrading))
                    throw Refused(
                        "The attachInternals() function cannot be called prior to the execution of the custom element constructor."
                    );
                return (wrapper.Internals = new DomInternals(dom._internalsPrototype, wrapper)).AsValue();

                JsException Refused(string why) => dom.Error("NotSupportedError", "attachInternals", "HTMLElement", why);
            }
        );
        JsObject p = _internalsPrototype = new JsObject(Realm.ObjectPrototype);
        Interface("ElementInternals", p, null, null);
        Getter(
            p,
            "shadowRoot",
            static (realm, self, _) => Of(realm).Wrap(((HtmlElement)InternalsThis(self).Owner.Node).ShadowRoot)
        );
        Getter(p, "states", static (_, self, _) => InternalsThis(self).States.AsValue());
        FormGetter("form", static (dom, element, _) => dom.Wrap(FormOf(element)));
        FormGetter("willValidate", static (dom, element, _) => dom.Page.WillValidate(element));
        FormGetter("validationMessage", static (dom, element, _) => dom.Page.ValidationMessage(element));
        FormGetter(
            "validity",
            static (dom, element, owner) => (owner.Validity ??= new DomValidity(dom._validityPrototype, element)).AsValue()
        );
        FormGetter(
            "labels",
            static (dom, element, _) => DomList.Static(dom.NodeListPrototype, dom, dom.LabelsOf(element)).AsValue()
        );
        foreach ((string name, bool report) in new[] { ("checkValidity", false), ("reportValidity", true) })
            Method(p, name, 0, (realm, self, _) => Of(realm).Page.CheckValidity(FormElement(self, name), report));
        Method(
            p,
            "setFormValue",
            1,
            static (realm, self, arguments) =>
            {
                HtmlElement element = FormElement(self, "setFormValue");
                RequireArguments(arguments, 1, "setFormValue", "ElementInternals");
                JsValue value = arguments[0];
                DomNode owner = InternalsThis(self).Owner;
                if (value.IsNull || value.IsUndefined)
                    owner.FormValue = null;
                else if (value.ObjectOrNull is DomFormData data)
                {
                    var copy = new DomFormData(Of(realm)._formDataPrototype);
                    foreach ((string name, JsValue entry) in data.Entries)
                        copy.Append(name, entry);
                    owner.FormValue = copy;
                }
                else
                {
                    var own = new DomFormData(Of(realm)._formDataPrototype);
                    own.Append("", value.ObjectOrNull is DomFile ? value : Text(realm, value));
                    owner.FormValue = own;
                }
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "setValidity",
            0,
            static (realm, self, arguments) =>
            {
                HtmlElement element = FormElement(self, "setValidity");
                FieldFaults faults = FieldFaults.None;
                if (Argument(arguments, 0).ObjectOrNull is { } flags)
                    foreach ((string name, FieldFaults fault) in ValidityMembers)
                        if (Operations.ToBoolean(flags.Get(name)))
                            faults |= fault;
                string message = Argument(arguments, 1) is { IsUndefined: false } text ? Text(realm, text) : "";
                if (faults != FieldFaults.None && message.Length == 0)
                    throw JsException.Type(
                        "Failed to execute 'setValidity' on 'ElementInternals': The second argument should not be empty if one or more flags in the first argument are true."
                    );
                DomNode owner = InternalsThis(self).Owner;
                (owner.OwnFaults, owner.CustomError) = (faults, faults == FieldFaults.None ? null : message);
                Of(realm).Page.CustomErrorChanged(element);
                return JsValue.Undefined;
            }
        );
        AddStateSet();

        void FormGetter(string name, Func<DomBindings, HtmlElement, DomNode, JsValue> read) =>
            Getter(p, name, (realm, self, _) => read(Of(realm), FormElement(self, name), InternalsThis(self).Owner));
    }

    private static DomInternals InternalsThis(JsValue self) =>
        self.ObjectOrNull as DomInternals ?? throw JsException.Type("Illegal invocation");

    private static HtmlElement FormElement(JsValue self, string member)
    {
        DomNode owner = InternalsThis(self).Owner;
        return owner.Definition is { IsFormAssociated: true }
            ? (HtmlElement)owner.Node
            : throw owner.Dom.Realm.DomException(
                "NotSupportedError",
                $"Failed to execute '{member}' on 'ElementInternals': The target element is not a form-associated custom element."
            );
    }

    private void AddStateSet()
    {
        JsObject p = _stateSetPrototype = new JsObject(Realm.ObjectPrototype);
        Interface("CustomStateSet", p, null, null);
        Getter(p, "size", static (_, self, _) => StatesThis(self).Names.Count);
        Method(
            p,
            "add",
            1,
            static (realm, self, arguments) =>
            {
                RequireArguments(arguments, 1, "add", "CustomStateSet");
                string name = Text(realm, arguments[0]);
                Heap.Allocate(Heap.ObjectBytes);
                if (StatesThis(self).Names.Add(name))
                    StatesThis(self).Changed();
                return self;
            }
        );
        Method(
            p,
            "has",
            1,
            static (realm, self, arguments) => StatesThis(self).Names.Contains(Text(realm, Argument(arguments, 0)))
        );
        Method(
            p,
            "delete",
            1,
            static (realm, self, arguments) =>
            {
                if (!StatesThis(self).Names.Remove(Text(realm, Argument(arguments, 0))))
                    return false;
                StatesThis(self).Changed();
                return true;
            }
        );
        Method(
            p,
            "clear",
            0,
            static (_, self, _) =>
            {
                StatesThis(self).Names.Clear();
                StatesThis(self).Changed();
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "forEach",
            1,
            static (realm, self, arguments) =>
            {
                if (Argument(arguments, 0).ObjectOrNull is not JsFunction callback)
                    throw JsException.Type(
                        "Failed to execute 'forEach' on 'CustomStateSet': parameter 1 is not of type 'Function'."
                    );
                foreach (string name in StatesThis(self).Names.ToArray())
                    callback.Call(Argument(arguments, 1), [name, name, self]);
                return JsValue.Undefined;
            }
        );
        foreach (string name in new[] { "values", "keys" })
            Method(
                p,
                name,
                0,
                static (realm, self, _) =>
                    ((JsFunction)realm.ArrayValues.AsObject).Call(
                        new JsArray(
                            realm.ArrayPrototype,
                            [.. StatesThis(self).Names.Select(static state => (JsValue)state)]
                        ).AsValue(),
                        []
                    )
            );
        p.Add(Realm.SymbolIterator, p.Get("values"), PropertyFlags.Hidden);
    }

    private static DomStateSet StatesThis(JsValue self) =>
        self.ObjectOrNull as DomStateSet ?? throw JsException.Type("Illegal invocation");

    internal FieldFaults OwnFaultsOf(HtmlElement element) => WrapperOf(element)?.OwnFaults ?? FieldFaults.None;

    /// <summary>What a form-associated custom element adds to its form's entries: with a name of "", the element's own.</summary>
    internal static List<FormEntry> FormValueOf(HtmlElement element) =>
        (element.RuntimeData as DomNode)?.FormValue is { } data ? EntriesOf(data) : [];

    private void FormWasReset(HtmlElement element)
    {
        if (DefinitionOf(element) is { FormReset: { } reset })
            Enqueue(element, reset);
    }

    internal void ResetControl(HtmlElement element) => FormWasReset(element);

    internal DomStateSet NewStates(HtmlElement element) => new(_stateSetPrototype, element, this);
}

/// <summary>An element's <c>ElementInternals</c>.</summary>
internal sealed class DomInternals(JsObject prototype, DomNode owner) : JsObject(prototype)
{
    private DomStateSet? _states;

    public DomNode Owner => owner;

    public DomStateSet States => _states ??= owner.Dom.NewStates((HtmlElement)owner.Node);

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(owner);
        tracer.Visit(_states);
    }
}

/// <summary>The states that <c>:state()</c> tells of an element.</summary>
internal sealed class DomStateSet(JsObject prototype, HtmlElement element, DomBindings dom) : JsObject(prototype)
{
    public HashSet<string> Names { get; } = element.CustomStates ??= new(StringComparer.Ordinal);

    public void Changed() => dom.Page.Styles.DefinedChanged(element);

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        foreach (string name in Names)
        {
            tracer.Add(Heap.ObjectBytes);
            tracer.VisitReference(name);
        }
    }
}
