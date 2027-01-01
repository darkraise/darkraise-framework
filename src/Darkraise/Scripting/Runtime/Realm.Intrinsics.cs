namespace Darkraise.Scripting.Runtime;

// The global value properties, the Error family and console, and what the other built-ins are added with.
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
        AddEval();
        AddArray();
        AddIteration();
        AddGenerators();
        AddErrors();
        AddNumber();
        AddBigInt();
        AddString();
        AddMath();
        AddJson();
        AddCollections();
        AddWeak();
        AddBuffers();
        AddReflect();
        AddProxy();
        AddStructuredClone();
        AddPromise();
        AddRegExp();
        AddDate();
        AddIntl();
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
                type == ErrorType.AggregateError ? 2 : 1,
                prototype,
                (realm, _, arguments) => NewError(realm, captured, arguments, null),
                (realm, arguments, newTarget) => NewError(realm, captured, arguments, newTarget)
            );
            prototype.Add("name", ErrorName(type), PropertyFlags.Hidden);
            prototype.Add("message", "", PropertyFlags.Hidden);
            if (error is null)
            {
                error = constructor;
                AddStack(error);
                Method(prototype, "toString", 0, static (realm, self, _) => ErrorToString(realm, self));
            }
            else
                constructor.SetPrototype(error);
        }
    }

    private static JsValue NewError(Realm realm, ErrorType type, ReadOnlySpan<JsValue> arguments, JsObject? newTarget)
    {
        // AggregateError(errors, message, options).
        JsValue errors = JsValue.Undefined;
        if (type == ErrorType.AggregateError)
        {
            errors = Argument(arguments, 0);
            arguments = arguments.Length > 0 ? arguments[1..] : arguments;
        }
        var error = new JsError(PrototypeFor(newTarget, realm.ErrorPrototype(type)))
        {
            Position = realm.Interpreter.CurrentPosition,
        };
        realm.AddStackTo(error);
        JsValue message = Argument(arguments, 0);
        if (!message.IsUndefined)
            error.Add("message", Operations.ToString(realm, message), PropertyFlags.Hidden);
        if (Argument(arguments, 1).ObjectOrNull is { } options && options.HasProperty("cause"))
            error.Add("cause", options.Get("cause"), PropertyFlags.Hidden);
        if (type == ErrorType.AggregateError)
        {
            var list = new JsArray(realm.ArrayPrototype);
            IteratorRecord.From(realm, errors, default, IterableUse.Argument).ForEach(list.Append);
            error.Add("errors", list.AsValue(), PropertyFlags.Hidden);
        }
        return error.AsValue();
    }

    private JsError NewAggregateError(JsArray errors, string message)
    {
        JsError error = CreateError(ErrorType.AggregateError, message, Interpreter.CurrentPosition);
        error.Add("errors", errors.AsValue(), PropertyFlags.Hidden);
        return error;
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
                        text = Operations.Concat(text, ConsoleText(realm, arguments[i]));
                    }
                    realm.Console(captured, text.AsStringUnchecked);
                    return JsValue.Undefined;
                }
            );
        }
    }

    // What the console shows of a value. No value fails in there: a proxy is not asked, and an object without a text of its own
    // is described.
    private static JsValue ConsoleText(Realm realm, JsValue value)
    {
        if (value.Tag == JsTag.Symbol)
            return value.ToString();
        if (value.ObjectOrNull is { IsProxy: true })
            return Operations.Describe(value);
        try
        {
            return Operations.ToStringValue(realm, value);
        }
        catch (JsException)
        {
            return Operations.Describe(value);
        }
    }
}
