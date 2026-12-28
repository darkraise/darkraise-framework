namespace Darkraise.Scripting.Runtime;

// Reflect: the object operations as functions, which report a refusal as false.
internal sealed partial class Realm
{
    private delegate JsValue ReflectCall(Realm realm, JsObject target, ReadOnlySpan<JsValue> arguments);

    private void AddReflect()
    {
        var reflect = new JsObject(ObjectPrototype);
        GlobalObject.Add("Reflect", reflect.AsValue(), PropertyFlags.Hidden);

        void Add(string name, int length, ReflectCall call) =>
            Method(
                reflect,
                name,
                length,
                (realm, _, arguments) =>
                    Argument(arguments, 0).ObjectOrNull is { } target
                        ? call(realm, target, arguments)
                        : throw JsException.Type($"Reflect.{name} called on non-object")
            );

        Add(
            "defineProperty",
            3,
            static (realm, target, arguments) =>
            {
                PropertyKey key = Operations.ToPropertyKey(realm, Argument(arguments, 1));
                return target.DefineOwnProperty(key, DescriptorFrom(Argument(arguments, 2)));
            }
        );
        Add(
            "deleteProperty",
            2,
            static (realm, target, arguments) => target.Delete(Operations.ToPropertyKey(realm, Argument(arguments, 1)))
        );
        Method(reflect, "apply", 3, static (realm, _, arguments) => ReflectApply(realm, arguments));
        Method(reflect, "construct", 2, static (realm, _, arguments) => ReflectConstruct(realm, arguments));
        Add(
            "get",
            2,
            static (realm, target, arguments) =>
            {
                PropertyKey key = Operations.ToPropertyKey(realm, Argument(arguments, 1));
                return target.Get(key, arguments.Length > 2 ? arguments[2] : target.AsValue());
            }
        );
        Add("getOwnPropertyDescriptor", 2, static (realm, _, arguments) => GetOwnPropertyDescriptor(realm, arguments));
        Add("getPrototypeOf", 1, static (_, target, _) => target.Prototype?.AsValue() ?? JsValue.Null);
        Add(
            "has",
            2,
            static (realm, target, arguments) => target.HasProperty(Operations.ToPropertyKey(realm, Argument(arguments, 1)))
        );
        Add("isExtensible", 1, static (_, target, _) => target.Extensible);
        Add("ownKeys", 1, static (realm, target, _) => AllOwnKeys(realm, target));
        Add(
            "preventExtensions",
            1,
            static (_, target, _) =>
            {
                target.Extensible = false;
                return true;
            }
        );
        Add(
            "set",
            3,
            static (realm, target, arguments) =>
            {
                PropertyKey key = Operations.ToPropertyKey(realm, Argument(arguments, 1));
                return target.Set(key, Argument(arguments, 2), arguments.Length > 3 ? arguments[3] : target.AsValue());
            }
        );
        Add("setPrototypeOf", 2, static (_, target, arguments) => target.SetPrototype(PrototypeArgument(Argument(arguments, 1))));
        reflect.Add(SymbolToStringTag, "Reflect", PropertyFlags.Configurable);
    }

    private static JsValue ReflectApply(Realm realm, ReadOnlySpan<JsValue> arguments)
    {
        JsValue target = Argument(arguments, 0);
        if (target.ObjectOrNull is not JsFunction function)
        {
            throw JsException.Type(
                $"Function.prototype.apply was called on {Operations.Describe(target)}, which is {(target.IsObject || target.IsNull ? "an" : "a")} {Operations.TypeOf(target)} and not a function"
            );
        }
        return function.Call(Argument(arguments, 1), ReflectArguments(realm, Argument(arguments, 2)));
    }

    private static JsValue ReflectConstruct(Realm realm, ReadOnlySpan<JsValue> arguments)
    {
        JsFunction function = ConstructorArgument(Argument(arguments, 0));
        JsFunction newTarget = arguments.Length > 2 ? ConstructorArgument(arguments[2]) : function;
        return function.Construct(ReflectArguments(realm, Argument(arguments, 1)), newTarget);
    }

    private static JsFunction ConstructorArgument(JsValue value) =>
        value.ObjectOrNull is JsFunction { IsConstructor: true } function
            ? function
            : throw JsException.Type(
                $"{(value.ObjectOrNull is JsFunction ? FunctionText(value) : Operations.Describe(value))} is not a constructor"
            );

    // Unlike apply's, the list is required.
    private static JsValue[] ReflectArguments(Realm realm, JsValue list) =>
        list.IsObject ? ArgumentList(realm, list) : throw JsException.Type("CreateListFromArrayLike called on non-object");

    private static JsValue AllOwnKeys(Realm realm, JsObject target)
    {
        var keys = new List<PropertyKey>();
        target.CollectOwnKeys(keys);
        var result = new JsArray(realm.ArrayPrototype);
        foreach (PropertyKey key in keys)
        {
            Heap.Step();
            result.Append(key.ToValue());
        }
        return result.AsValue();
    }
}
