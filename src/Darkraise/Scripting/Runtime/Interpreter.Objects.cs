using System.Runtime.CompilerServices;
using System.Text;
using Darkraise.Scripting.Compiling;

namespace Darkraise.Scripting.Runtime;

// What the instructions for calls, classes, patterns, spreads and templates do.
internal sealed partial class Interpreter
{
    // Null for one the compiler left out.
    private static string? TextAt(FunctionTemplate t, int text) =>
        text >= 0 ? t.Constants[text].AsStringUnchecked
        : text <= FunctionTemplate.FirstSourceText ? t.SourceTextAt(text)
        : null;

    // Calls.

    // Calls what is not itself a script's function: gives the frame to enter when a script's function is behind `call`,
    // `apply` or a binding, else the built-in's result.
    internal Frame? CallOther(
        in JsValue callee,
        in JsValue self,
        ReadOnlySpan<JsValue> arguments,
        FunctionTemplate t,
        int text,
        out JsValue result
    )
    {
        if (callee.ObjectOrNull is not JsFunction function)
            throw JsException.Type($"{TextAt(t, text)} is not a function");
        // The result may take the callee's place.
        JsValue thisValue = self;
        result = default;
        if (function.IsForwarder)
        {
            function = Forward(function, ref thisValue, ref arguments);
            if (function is ScriptFunction script)
                return NewFrame(script, thisValue, arguments, null);
        }
        if (function is NativeFunction { IsResumption: true } native)
        {
            JsValue value = arguments.Length > 0 ? arguments[0] : JsValue.Undefined;
            if (native.Resumes is { } mode && thisValue.ObjectOrNull is JsGenerator generator)
            {
                Frame? frame = Resume(generator, mode, value, Delivery.Result, out JsValue last);
                if (frame is null)
                {
                    result = _realm.IteratorResult(last, done: true);
                    Step();
                }
                return frame;
            }
            if (native.ResumesAsync is { } asyncMode && thisValue.ObjectOrNull is JsAsyncGenerator asyncGenerator)
            {
                Step();
                return Request(asyncGenerator, asyncMode, value, out result);
            }
        }
        result = function.Call(thisValue, arguments);
        // What a built-in did may ask for a check, and no jump back need follow.
        Step();
        return null;
    }

    // Follows `call`, `apply` and bound functions to the function they run, its `this` and its arguments.
    private JsFunction Forward(JsFunction function, ref JsValue thisValue, ref ReadOnlySpan<JsValue> arguments)
    {
        while (function.IsForwarder)
        {
            Step();
            if (function is BoundFunction bound)
            {
                function = bound.Forward(ref thisValue, ref arguments);
                continue;
            }
            var method = (NativeFunction)function;
            function =
                thisValue.ObjectOrNull as JsFunction
                ?? throw JsException.Type(
                    $"Function.prototype.{method.Name} was called on {Operations.Describe(thisValue)}, which is {Operations.TypeOf(thisValue)} and not a function"
                );
            thisValue = arguments.Length > 0 ? arguments[0] : JsValue.Undefined;
            if (method.Forwarding == Forwarding.Apply)
                arguments = arguments.Length > 1 ? Realm.ArgumentList(_realm, arguments[1]) : [];
            else
                arguments = arguments.Length > 1 ? arguments[1..] : [];
        }
        return function;
    }

    public JsValue CallForwarded(JsFunction function, JsValue thisValue, ReadOnlySpan<JsValue> arguments)
    {
        EnsureStack();
        function = Forward(function, ref thisValue, ref arguments);
        return function.Call(thisValue, arguments);
    }

    private static JsFunction ConstructorAt(JsValue value, FunctionTemplate t, int text) =>
        value.ObjectOrNull is JsFunction { IsConstructor: true } constructor
            ? constructor
            : throw JsException.Type($"{TextAt(t, text)} is not a constructor");

    private JsFunction SuperConstructorAt(JsValue value, FunctionTemplate t, int className)
    {
        if (value.ObjectOrNull is JsFunction { IsConstructor: true } constructor)
            return constructor;
        // A class that extends null inherits from Function.prototype.
        string parent = ReferenceEquals(value.Ref, _realm.FunctionPrototype) ? "null" : Operations.Describe(value);
        string name = TextAt(t, className) is { Length: > 0 } text ? text : "anonymous class";
        throw JsException.Type($"Super constructor {parent} of {name} is not a constructor");
    }

    // Classes.

    private static JsException UnboundThis() =>
        JsException.Reference(
            "Must call super constructor in derived class before accessing 'this' or returning from derived constructor"
        );

    private static JsException BoundThis() => JsException.Reference("Super constructor may only be called once");

    private static JsValue DerivedResult(JsValue value, JsValue self)
    {
        if (value.IsObject)
            return value;
        if (!value.IsUndefined)
            throw JsException.Type("Derived constructors may only return object or undefined");
        return self.IsEmpty ? throw UnboundThis() : self;
    }

    // Makes a class's constructor and its prototype, the constructor's home object; a null superclass is `extends null`.
    private ScriptFunction DefineClass(FunctionTemplate template, Environment? environment, JsValue? superclass)
    {
        JsObject? parentPrototype = _realm.ObjectPrototype;
        JsObject parentConstructor = _realm.FunctionPrototype;
        if (superclass is { } value)
        {
            parentPrototype = null;
            if (!value.IsNull)
            {
                if (value.ObjectOrNull is not JsFunction { IsConstructor: true } parent)
                    throw JsException.Type($"Class extends value {Operations.Describe(value)} is not a constructor or null");
                JsValue inherited = parent.Get("prototype");
                if (inherited is { IsObject: false, IsNull: false })
                {
                    throw JsException.Type(
                        $"Class extends value does not have valid prototype property {Operations.Describe(inherited)}"
                    );
                }
                parentPrototype = inherited.ObjectOrNull;
                parentConstructor = parent;
            }
        }
        var prototype = new JsObject(parentPrototype);
        var constructor = new ScriptFunction(_realm, template, environment) { HomeObject = prototype };
        constructor.SetPrototype(parentConstructor);
        constructor.Add("prototype", prototype.AsValue(), PropertyFlags.None);
        prototype.Add("constructor", constructor.AsValue(), PropertyFlags.Hidden);
        return constructor;
    }

    private static string Prefix(MemberFlags flags) =>
        (flags & (MemberFlags.Getter | MemberFlags.Setter)) switch
        {
            MemberFlags.Getter => "get ",
            MemberFlags.Setter => "set ",
            _ => "",
        };

    private static void DefineMember(JsObject target, in PropertyKey key, ScriptFunction function, MemberFlags flags)
    {
        function.HomeObject = target;
        PropertyFlags attributes = PropertyFlags.Hidden;
        if ((flags & MemberFlags.Enumerable) != 0)
            attributes |= PropertyFlags.Enumerable;
        PropertyDescriptor descriptor = (flags & (MemberFlags.Getter | MemberFlags.Setter)) switch
        {
            MemberFlags.Getter => PropertyDescriptor.GetterOnly(function, attributes),
            MemberFlags.Setter => PropertyDescriptor.SetterOnly(function, attributes),
            _ => PropertyDescriptor.Data(function.AsValue(), attributes),
        };
        if (!target.DefineOwnProperty(key, descriptor))
            throw JsException.Type($"Cannot redefine property: {Operations.KeyText(key)}");
    }

    // SetFunctionName: a computed key names the function; a class with its own static `name` keeps it.
    private static void NameFunction(JsObject function, in PropertyKey key, string prefix)
    {
        if (function.TryGetOwnProperty("name", out PropertyDescriptor own) && !(own.Value.IsString && !own.IsAccessor))
            return;
        JsValue name =
            !key.IsSymbol ? key.Name
            : key.Symbol.Description is { } description ? Operations.Concat(Operations.Concat("[", description), "]")
            : "";
        function.DefineOwnProperty("name", PropertyDescriptor.Data(Operations.Concat(prefix, name), PropertyFlags.Configurable));
    }

    // A field is created, not assigned: setters and read-only properties of the prototypes do not matter.
    private static void DefineClassField(JsObject target, in PropertyKey key, JsValue value)
    {
        if (target.CreateDataProperty(key, value))
            return;
        string name = Operations.KeyText(key);
        throw JsException.Type(
            target.HasOwnProperty(key)
                ? $"Cannot redefine property: {name}"
                : $"Cannot define property {name}, object is not extensible"
        );
    }

    // Private names.

    private static PrivateName PrivateNameAt(JsValue value) => (PrivateName)value.Ref!;

    private static void DefinePrivate(JsObject target, PrivateName name, JsValue value)
    {
        if (target.HasPrivate(name))
            throw JsException.Type($"Cannot initialize {name.Text} twice on the same object");
        target.AddPrivate(name, value, null, null, PropertyFlags.Writable);
    }

    private static void DefinePrivateMember(JsObject target, PrivateName name, JsObject function, MemberFlags flags)
    {
        bool getter = (flags & MemberFlags.Getter) != 0;
        bool setter = (flags & MemberFlags.Setter) != 0;
        ref PropertyMap.Slot existing = ref target.FindPrivate(name);
        if (Unsafe.IsNullRef(ref existing))
        {
            if (getter || setter)
                target.AddPrivate(name, default, getter ? function : null, setter ? function : null, PropertyFlags.Accessor);
            else
                target.AddPrivate(name, function.AsValue(), null, null, PropertyFlags.None);
        }
        else if (getter && existing.Getter is null && existing.Setter is not null)
            existing.Getter = function;
        else if (setter && existing.Setter is null && existing.Getter is not null)
            existing.Setter = function;
        else
        {
            throw JsException.Type($"Cannot initialize private methods of class {name.ClassName} twice on the same object");
        }
    }

    private static JsException WithoutPrivate(PrivateName name, string field) =>
        JsException.Type(
            name.Kind switch
            {
                PrivateKind.Method => $"Receiver must be an instance of class {name.ClassName}",
                PrivateKind.StaticMethod => $"Receiver must be class {name.ClassName}",
                _ => field,
            }
        );

    private static JsValue GetPrivate(JsValue target, PrivateName name)
    {
        if (target.IsUndefined || target.IsNull)
        {
            throw JsException.Type($"Cannot read properties of {(target.IsNull ? "null" : "undefined")} (reading '{name.Text}')");
        }
        if (target.ObjectOrNull is { } owner)
        {
            ref PropertyMap.Slot slot = ref owner.FindPrivate(name);
            if (!Unsafe.IsNullRef(ref slot))
            {
                if ((slot.Flags & PropertyFlags.Accessor) == 0)
                    return slot.Value;
                return slot.Getter is JsFunction getter
                    ? getter.CallHeld(target, [])
                    : throw JsException.Type($"'{name.Text}' was defined without a getter");
            }
        }
        throw WithoutPrivate(name, $"Cannot read private member {name.Text} from an object whose class did not declare it");
    }

    private static void SetPrivate(JsValue target, PrivateName name, JsValue value)
    {
        if (target.IsUndefined || target.IsNull)
        {
            throw JsException.Type($"Cannot set properties of {(target.IsNull ? "null" : "undefined")} (setting '{name.Text}')");
        }
        if (target.ObjectOrNull is { } owner)
        {
            ref PropertyMap.Slot slot = ref owner.FindPrivate(name);
            if (!Unsafe.IsNullRef(ref slot))
            {
                if ((slot.Flags & PropertyFlags.Accessor) != 0)
                {
                    if (slot.Setter is not JsFunction setter)
                        throw JsException.Type($"'{name.Text}' was defined without a setter");
                    setter.CallHeld(target, [value]);
                    return;
                }
                if ((slot.Flags & PropertyFlags.Writable) == 0)
                    throw JsException.Type($"Private method '{name.Text}' is not writable");
                slot.Value = value;
                return;
            }
        }
        throw WithoutPrivate(name, $"Cannot write private member {name.Text} to an object whose class did not declare it");
    }

    private JsValue GetSuper(Frame f, JsValue self, JsValue key)
    {
        PropertyKey name = Operations.ToPropertyKey(_realm, key);
        return f.Function!.HomeObject!.Prototype is { } parent
            ? parent.Get(name, self)
            : throw JsException.Type($"Cannot read properties of null (reading '{Operations.KeyText(name)}')");
    }

    private void SetSuper(Frame f, JsValue self, JsValue key, JsValue value)
    {
        PropertyKey name = Operations.ToPropertyKey(_realm, key);
        if (f.Function!.HomeObject!.Prototype is not { } parent)
            throw JsException.Type($"Cannot set properties of null (setting '{Operations.KeyText(name)}')");
        if (!parent.Set(name, value, self) && f.Template.Strict)
            throw JsException.Type($"Cannot assign to read only property '{Operations.KeyText(name)}' of object");
    }

    // Patterns and spreads.

    internal static IteratorRecord IteratorAt(JsValue[] s, int register) => (IteratorRecord)s[register].Ref!;

    private void Spread(JsArray array, JsValue iterable, string? text, IterableUse use) =>
        AppendAll(array, IteratorRecord.From(_realm, iterable, text, use));

    private JsArray Rest(IteratorRecord iterator)
    {
        var rest = new JsArray(_realm.ArrayPrototype);
        AppendAll(rest, iterator);
        return rest;
    }

    private void AppendAll(JsArray array, IteratorRecord iterator)
    {
        while (iterator.MoveNext(out JsValue value))
        {
            Step();
            array.Append(value);
        }
    }

    private JsValue ObjectRest(JsValue source, ReadOnlySpan<JsValue> keys)
    {
        var excluded = new HashSet<PropertyKey>();
        foreach (JsValue key in keys)
            excluded.Add(Operations.ToPropertyKey(_realm, key));
        var rest = new JsObject(_realm.ObjectPrototype);
        Operations.CopyProperties(_realm, rest, source, excluded);
        return rest.AsValue();
    }

    // `text` is what is destructured as the source shows it, or one of the compiler's PatternText values.
    private static JsException CannotDestructure(JsValue value, int text, int key, FunctionTemplate t)
    {
        string kind = value.IsNull ? "null" : "undefined";
        string? property = TextAt(t, key);
        if (text == PatternText.Nested && property is not null)
            return JsException.Type($"Cannot read properties of {kind} (reading '{property}')");
        string source = TextAt(t, text) ?? kind;
        return JsException.Type(
            property is null
                ? $"Cannot destructure '{source}' as it is {kind}."
                : $"Cannot destructure property '{property}' of '{source}' as it is {kind}."
        );
    }

    // Templates.

    // Joins a template's parts. A part that makes up most of a long text is joined, not copied, so a page that grows
    // its text with `${html}<li>…` copies each row once, as `html += …` does.
    private static JsValue Concatenate(ReadOnlySpan<JsValue> parts)
    {
        long length = 0;
        int longest = 0;
        for (int i = 0; i < parts.Length; i++)
        {
            length += parts[i].StringLength;
            if (length > Realm.MaxStringLength)
                throw JsException.Range("Invalid string length");
            if (parts[i].StringLength > parts[longest].StringLength)
                longest = i;
        }
        if (parts.Length > 1 && parts[longest].StringLength is >= JsRope.MinLength and var most && most > length / 2)
        {
            JsValue head = Operations.Concat(Copied(parts[..longest]), parts[longest]);
            return Operations.Concat(head, Copied(parts[(longest + 1)..]));
        }
        return Copied(parts);
    }

    private static JsValue Copied(ReadOnlySpan<JsValue> parts)
    {
        if (parts.Length == 1)
            return parts[0];
        int length = 0;
        foreach (JsValue part in parts)
            length += part.StringLength;
        Heap.Allocate(Heap.StringBytes(length));
        var text = new StringBuilder(length);
        foreach (JsValue part in parts)
            text.Append(part.AsStringUnchecked);
        return text.ToString();
    }
}
