namespace Darkraise.Scripting.Runtime;

// The intrinsics the interpreter itself needs: the prototypes, Object, Function, Array, the Error family, the global
// value properties and console. The rest of the built-ins are added on top.
internal sealed partial class Realm
{
    private void AddIntrinsics()
    {
        JsValue global = GlobalObject.AsValue();
        GlobalObject.Add("globalThis", global, PropertyFlags.Hidden);
        GlobalObject.Add("NaN", double.NaN, PropertyFlags.None);
        GlobalObject.Add("Infinity", double.PositiveInfinity, PropertyFlags.None);
        GlobalObject.Add("undefined", JsValue.Undefined, PropertyFlags.None);

        AddObject();
        AddFunction();
        AddArray();
        AddIteration();
        AddErrors();
        AddConsole();
    }

    private NativeFunction Constructor(string name, int length, JsObject prototype, NativeCall call, NativeConstruct? construct)
    {
        var constructor = new NativeFunction(this, name, length, call, construct);
        constructor.Add("prototype", prototype.AsValue(), PropertyFlags.None);
        prototype.Add("constructor", constructor.AsValue(), PropertyFlags.Hidden);
        GlobalObject.Add(name, constructor.AsValue(), PropertyFlags.Hidden);
        return constructor;
    }

    private static JsValue Argument(ReadOnlySpan<JsValue> arguments, int index) =>
        index < arguments.Length ? arguments[index] : JsValue.Undefined;

    // %Object%: called for a class that extends it, it makes an object of that class.
    private NativeFunction? _objectConstructor;

    private void AddObject()
    {
        _objectConstructor = Constructor(
            "Object",
            1,
            ObjectPrototype,
            static (realm, _, arguments) => ObjectFrom(realm, Argument(arguments, 0)),
            static (realm, arguments, newTarget) =>
                ReferenceEquals(newTarget, realm._objectConstructor)
                    ? ObjectFrom(realm, Argument(arguments, 0))
                    : new JsObject(PrototypeFor(newTarget, realm.ObjectPrototype)).AsValue()
        );
        Method(
            ObjectPrototype,
            "hasOwnProperty",
            1,
            static (realm, self, arguments) =>
            {
                PropertyKey key = Operations.ToPropertyKey(realm, Argument(arguments, 0));
                return Operations.ToObject(realm, self).HasOwnProperty(key);
            }
        );
        Method(ObjectPrototype, "toString", 0, static (realm, self, _) => ObjectToString(realm, self));
        Method(ObjectPrototype, "valueOf", 0, static (realm, self, _) => Operations.ToObject(realm, self).AsValue());
    }

    private static JsValue ObjectFrom(Realm realm, JsValue value) =>
        value.IsNullish ? new JsObject(realm.ObjectPrototype).AsValue() : Operations.ToObject(realm, value).AsValue();

    private static JsValue ObjectToString(Realm realm, JsValue self)
    {
        if (self.IsUndefined)
            return "[object Undefined]";
        if (self.IsNull)
            return "[object Null]";
        JsObject obj = Operations.ToObject(realm, self);
        JsValue tag = obj.Get(realm.SymbolToStringTag, self);
        return Operations.Concat(Operations.Concat("[object ", tag.IsString ? tag : obj.Class), "]");
    }

    private void AddFunction()
    {
        NativeCall refuse = static (_, _, _) =>
            throw JsException.Type("Code generation from strings disallowed for this context");
        Constructor("Function", 1, FunctionPrototype, refuse, (realm, arguments, _) => refuse(realm, default, arguments));
        FunctionPrototype.Add("length", 0, PropertyFlags.Configurable);
        FunctionPrototype.Add("name", "", PropertyFlags.Configurable);
    }

    private void AddArray()
    {
        Constructor(
            "Array",
            1,
            ArrayPrototype,
            static (realm, _, arguments) => NewArray(realm, arguments, null),
            static (realm, arguments, newTarget) => NewArray(realm, arguments, newTarget)
        );
    }

    private static JsValue NewArray(Realm realm, ReadOnlySpan<JsValue> arguments, JsObject? newTarget)
    {
        JsObject prototype = PrototypeFor(newTarget, realm.ArrayPrototype);
        if (arguments.Length != 1 || !arguments[0].IsNumber)
            return new JsArray(prototype, arguments.ToArray()).AsValue();
        double length = arguments[0].Number;
        if (length != Operations.ToUint32(length))
            throw JsException.Range("Invalid array length");
        var array = new JsArray(prototype);
        array.DefineOwnProperty("length", PropertyDescriptor.ValueOnly(length));
        return array.AsValue();
    }

    private static string ErrorName(ErrorType type) => type == ErrorType.UriError ? "URIError" : type.ToString();

    private void AddErrors()
    {
        NativeFunction? error = null;
        foreach (ErrorType type in Enum.GetValues<ErrorType>())
        {
            JsObject prototype = type == ErrorType.Error ? new JsObject(ObjectPrototype) : new JsObject(_errorPrototypes[0]);
            _errorPrototypes[(int)type] = prototype;
            ErrorType captured = type;
            NativeFunction constructor = Constructor(
                ErrorName(type),
                1,
                prototype,
                (realm, _, arguments) => NewError(realm, captured, arguments, null),
                (realm, arguments, newTarget) => NewError(realm, captured, arguments, newTarget)
            );
            prototype.Add("name", ErrorName(type), PropertyFlags.Hidden);
            prototype.Add("message", "", PropertyFlags.Hidden);
            if (error is null)
            {
                error = constructor;
                Method(prototype, "toString", 0, static (realm, self, _) => ErrorToString(realm, self));
            }
            else
                constructor.SetPrototype(error);
        }
    }

    private static JsValue NewError(Realm realm, ErrorType type, ReadOnlySpan<JsValue> arguments, JsObject? newTarget)
    {
        var error = new JsError(PrototypeFor(newTarget, realm.ErrorPrototype(type)))
        {
            Position = realm.Interpreter.CurrentPosition,
        };
        JsValue message = Argument(arguments, 0);
        if (!message.IsUndefined)
            error.Add("message", Operations.ToString(realm, message), PropertyFlags.Hidden);
        if (Argument(arguments, 1).ObjectOrNull is { } options && options.HasProperty("cause"))
            error.Add("cause", options.Get("cause"), PropertyFlags.Hidden);
        return error.AsValue();
    }

    private static JsValue ErrorToString(Realm realm, JsValue self)
    {
        if (self.ObjectOrNull is not { } obj)
            throw JsException.Type("Error.prototype.toString requires that 'this' be an Object");
        JsValue name = obj.Get("name", self);
        JsValue message = obj.Get("message", self);
        JsValue nameText = name.IsUndefined ? "Error" : Operations.ToStringValue(realm, name);
        JsValue messageText = message.IsUndefined ? "" : Operations.ToStringValue(realm, message);
        if (nameText.StringLength == 0 || messageText.StringLength == 0)
            return Operations.Concat(nameText, messageText);
        return Operations.Concat(Operations.Concat(nameText, ": "), messageText);
    }

    private void AddConsole()
    {
        var console = new JsObject(ObjectPrototype);
        GlobalObject.Add("console", console.AsValue(), PropertyFlags.Hidden);
        foreach (ScriptConsoleLevel level in Enum.GetValues<ScriptConsoleLevel>())
        {
            ScriptConsoleLevel captured = level;
            Method(
                console,
                level.ToString().ToLowerInvariant(),
                0,
                (realm, _, arguments) =>
                {
                    if (realm.Console is null)
                        return JsValue.Undefined;
                    JsValue text = "";
                    for (int i = 0; i < arguments.Length; i++)
                    {
                        if (i > 0)
                            text = Operations.Concat(text, " ");
                        JsValue argument = arguments[i];
                        text = Operations.Concat(
                            text,
                            argument.Tag == JsTag.Symbol ? argument.ToString() : Operations.ToStringValue(realm, argument)
                        );
                    }
                    realm.Console(captured, text.AsStringUnchecked);
                    return JsValue.Undefined;
                }
            );
        }
    }
}
