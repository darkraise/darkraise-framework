using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

// The constraint validation API (HTML §4.10.20.3).
internal sealed partial class DomBindings
{
    private JsObject _validityPrototype = null!;

    private void AddValidityState()
    {
        JsObject p = _validityPrototype = new JsObject(Realm.ObjectPrototype);
        Interface("ValidityState", p, null, null);
        (string Name, FieldFaults Fault)[] members =
        [
            ("valueMissing", FieldFaults.ValueMissing),
            ("typeMismatch", FieldFaults.TypeMismatch),
            ("patternMismatch", FieldFaults.PatternMismatch),
            ("tooLong", FieldFaults.TooLong),
            ("tooShort", FieldFaults.TooShort),
            ("rangeUnderflow", FieldFaults.RangeUnderflow),
            ("rangeOverflow", FieldFaults.RangeOverflow),
            ("stepMismatch", FieldFaults.StepMismatch),
            ("badInput", FieldFaults.BadInput),
            ("customError", FieldFaults.CustomError),
        ];
        foreach ((string name, FieldFaults fault) in members)
            Getter(p, name, (realm, self, _) => (Of(realm).Page.FaultsOf(ValidityThis(self)) & fault) != 0);
        Getter(p, "valid", static (realm, self, _) => Of(realm).Page.FaultsOf(ValidityThis(self)) == FieldFaults.None);
    }

    private static HtmlElement ValidityThis(JsValue self) =>
        (self.ObjectOrNull as DomValidity)?.Element ?? throw JsException.Type("Illegal invocation");

    internal string? CustomErrorOf(HtmlElement element) => WrapperOf(element)?.CustomError;

    private void AddValidityChecks(JsObject p)
    {
        foreach ((string name, bool report) in new[] { ("checkValidity", false), ("reportValidity", true) })
            Method(p, name, 0, (realm, self, _) => Of(realm).Page.CheckValidity(ElementThis(self), report));
    }

    private void AddValidation(JsObject p)
    {
        AddValidityChecks(p);
        Getter(p, "willValidate", static (realm, self, _) => Of(realm).Page.WillValidate(ElementThis(self)));
        Getter(
            p,
            "validationMessage",
            static (realm, self, _) =>
            {
                string message = Of(realm).Page.ValidationMessage(ElementThis(self));
                Heap.Allocate(Heap.StringBytes(message.Length));
                return message;
            }
        );
        Getter(
            p,
            "validity",
            static (_, self, _) =>
            {
                DomNode node = ElementWrapper(self);
                return (node.Validity ??= new DomValidity(node.Dom._validityPrototype, ElementThis(self))).AsValue();
            }
        );
        Method(
            p,
            "setCustomValidity",
            1,
            static (realm, self, arguments) =>
            {
                DomNode node = ElementWrapper(self);
                if (arguments.Length == 0)
                    throw JsException.Type(
                        $"Failed to execute 'setCustomValidity' on '{ControlType(ElementThis(self))}': 1 argument required, but only 0 present."
                    );
                string error = Text(realm, arguments[0]);
                node.CustomError = error.Length > 0 ? error : null;
                node.Dom.Page.CustomErrorChanged(ElementThis(self));
                return JsValue.Undefined;
            }
        );
    }

    private static string ControlType(HtmlElement element) =>
        element.LocalName switch
        {
            "input" => "HTMLInputElement",
            "textarea" => "HTMLTextAreaElement",
            "select" => "HTMLSelectElement",
            "button" => "HTMLButtonElement",
            "fieldset" => "HTMLFieldSetElement",
            _ => "HTMLOutputElement",
        };
}

/// <summary>A control's <c>validity</c>, which reads the control each time.</summary>
internal sealed class DomValidity(JsObject prototype, HtmlElement element) : JsObject(prototype)
{
    public HtmlElement Element { get; } = element;

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        DomBindings.TraceTree(tracer, Element);
    }
}
