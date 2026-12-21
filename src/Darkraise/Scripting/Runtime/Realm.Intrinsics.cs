using System.Text;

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
        AddErrors();
        AddConsole();
    }

    private NativeFunction Constructor(string name, int length, JsObject prototype, NativeCall call, NativeConstruct construct)
    {
        var constructor = new NativeFunction(this, name, length, call, construct);
        constructor.Add("prototype", prototype.AsValue(), PropertyFlags.None);
        prototype.Add("constructor", constructor.AsValue(), PropertyFlags.Hidden);
        GlobalObject.Add(name, constructor.AsValue(), PropertyFlags.Hidden);
        return constructor;
    }

    private static JsValue Argument(ReadOnlySpan<JsValue> arguments, int index) =>
        index < arguments.Length ? arguments[index] : JsValue.Undefined;

    private void AddObject()
    {
        Constructor(
            "Object",
            1,
            ObjectPrototype,
            static (realm, _, arguments) => ObjectFrom(realm, Argument(arguments, 0)),
            static (realm, arguments, _) => ObjectFrom(realm, Argument(arguments, 0))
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

    public static string ObjectToString(Realm realm, JsValue self)
    {
        if (self.IsUndefined)
            return "[object Undefined]";
        if (self.IsNull)
            return "[object Null]";
        JsObject obj = Operations.ToObject(realm, self);
        JsValue tag = obj.Get(realm.SymbolToStringTag, self);
        return $"[object {(tag.IsString ? tag.AsStringUnchecked : obj.Class)}]";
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
            static (realm, _, arguments) => NewArray(realm, arguments),
            static (realm, arguments, _) => NewArray(realm, arguments)
        );
    }

    private static JsValue NewArray(Realm realm, ReadOnlySpan<JsValue> arguments)
    {
        if (arguments.Length != 1 || !arguments[0].IsNumber)
            return new JsArray(realm.ArrayPrototype, arguments.ToArray()).AsValue();
        double length = arguments[0].Number;
        if (length != Operations.ToUint32(length))
            throw JsException.Range("Invalid array length");
        var array = new JsArray(realm.ArrayPrototype);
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
        JsObject prototype = newTarget?.Get("prototype").ObjectOrNull ?? realm.ErrorPrototype(type);
        var error = new JsError(prototype) { Position = realm.Interpreter.CurrentPosition };
        JsValue message = Argument(arguments, 0);
        if (!message.IsUndefined)
            error.Add("message", Operations.ToString(realm, message), PropertyFlags.Hidden);
        if (Argument(arguments, 1).ObjectOrNull is { } options && options.HasProperty("cause"))
            error.Add("cause", options.Get("cause"), PropertyFlags.Hidden);
        return error.AsValue();
    }

    public static string ErrorToString(Realm realm, JsValue self)
    {
        if (self.ObjectOrNull is not { } obj)
            throw JsException.Type("Error.prototype.toString requires that 'this' be an Object");
        JsValue name = obj.Get("name", self);
        JsValue message = obj.Get("message", self);
        string nameText = name.IsUndefined ? "Error" : Operations.ToString(realm, name);
        string messageText = message.IsUndefined ? "" : Operations.ToString(realm, message);
        if (nameText.Length == 0)
            return messageText;
        return messageText.Length == 0 ? nameText : $"{nameText}: {messageText}";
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
                    var text = new StringBuilder();
                    for (int i = 0; i < arguments.Length; i++)
                    {
                        if (i > 0)
                            text.Append(' ');
                        text.Append(
                            arguments[i].Tag == JsTag.Symbol ? arguments[i].ToString() : Operations.ToString(realm, arguments[i])
                        );
                        if (text.Length > MaxStringLength)
                            throw JsException.Range("Invalid string length");
                    }
                    realm.Console(captured, text.ToString());
                    return JsValue.Undefined;
                }
            );
        }
    }
}
