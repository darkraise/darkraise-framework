using Darkraise.Scripting.Compiling;

namespace Darkraise.Scripting.Runtime;

/// <summary>The abstract operations of ECMAScript the interpreter and built-ins share: conversions, comparison, operators.</summary>
internal static class Operations
{
    // Type conversion.

    public static bool ToBoolean(in JsValue value) =>
        value.Tag switch
        {
            JsTag.Boolean => value.Number != 0,
            JsTag.Number => !(value.Number == 0 || double.IsNaN(value.Number)),
            JsTag.String => value.StringLength != 0,
            JsTag.Symbol or JsTag.Object => true,
            JsTag.BigInt => !value.AsBigInt.IsZero,
            _ => false,
        };

    public static double ToNumber(Realm realm, JsValue value) =>
        PrimitiveToNumber(value.Tag == JsTag.Object ? ToPrimitive(realm, value, PreferredType.Number) : value);

    public static double PrimitiveToNumber(JsValue value) =>
        value.Tag switch
        {
            JsTag.Number => value.Number,
            JsTag.Boolean => value.Number,
            JsTag.String => ParseNumber(value),
            JsTag.Null => 0,
            JsTag.Symbol => throw JsException.Type("Cannot convert a Symbol value to a number"),
            JsTag.BigInt => throw JsException.Type("Cannot convert a BigInt value to a number"),
            _ => double.NaN,
        };

    // ToNumeric: a number or a BigInt.
    public static JsValue ToNumeric(Realm realm, JsValue value)
    {
        value = ToPrimitive(realm, value, PreferredType.Number);
        return value.Tag == JsTag.BigInt ? value : PrimitiveToNumber(value);
    }

    // What Number() makes of a numeric.
    public static double NumericToNumber(JsValue numeric) =>
        numeric.Tag == JsTag.BigInt ? JsBigInt.ToDouble(numeric.AsBigInt) : numeric.Number;

    // An operator over two numerics that are not both numbers.
    public static JsValue BigIntOperator(OpCode op, in JsValue a, in JsValue b) =>
        a.Tag == JsTag.BigInt && b.Tag == JsTag.BigInt
            ? JsBigInt.Apply(op, a.AsBigInt, b.AsBigInt)
            : throw JsException.Type("Cannot mix BigInt and other types, use explicit conversions");

    private static double ParseNumber(JsValue text)
    {
        Heap.StepText(text.StringLength);
        return NumberFormatter.Parse(text.AsStringUnchecked);
    }

    public static string ToString(Realm realm, JsValue value) =>
        value.Tag switch
        {
            JsTag.String => value.AsStringUnchecked,
            JsTag.Number => NumberFormatter.ToString(value.Number),
            JsTag.Boolean => value.Number != 0 ? "true" : "false",
            JsTag.Null => "null",
            JsTag.Symbol => throw JsException.Type("Cannot convert a Symbol value to a string"),
            JsTag.BigInt => value.ToString(),
            JsTag.Object => ToString(realm, ToPrimitive(realm, value, PreferredType.String)),
            _ => "undefined",
        };

    public static PropertyKey ToPropertyKey(Realm realm, JsValue value)
    {
        switch (value.Tag)
        {
            case JsTag.String:
                Heap.StepText(value.StringLength);
                return new PropertyKey(value.AsStringUnchecked);
            case JsTag.Symbol:
                return new PropertyKey((JsSymbol)value.Ref!);
            case JsTag.Number:
                double number = value.Number;
                if (number >= 0 && number < uint.MaxValue && number == (uint)number)
                    return new PropertyKey(NumberFormatter.ToString((uint)number));
                return new PropertyKey(NumberFormatter.ToString(number));
            case JsTag.Object:
                return ToPropertyKey(realm, ToPrimitive(realm, value, PreferredType.String));
            default:
                return new PropertyKey(ToString(realm, value));
        }
    }

    public static JsObject ToObject(Realm realm, JsValue value)
    {
        switch (value.Tag)
        {
            case JsTag.Object:
                return value.AsObject;
            case JsTag.Undefined or JsTag.Null:
                throw JsException.Type($"Cannot convert undefined or null to object");
            case JsTag.String:
                return new JsPrimitiveObject(realm.StringPrototype, value);
            case JsTag.Number:
                return new JsPrimitiveObject(realm.NumberPrototype, value);
            case JsTag.Boolean:
                return new JsPrimitiveObject(realm.BooleanPrototype, value);
            case JsTag.BigInt:
                return new JsPrimitiveObject(realm.BigIntPrototype, value);
            default:
                return new JsPrimitiveObject(realm.SymbolPrototype, value);
        }
    }

    public enum PreferredType
    {
        Default,
        Number,
        String,
    }

    // Converts an operand while the other, converted before it, counts as held.
    private static JsValue SecondToPrimitive(
        Realm realm,
        JsValue value,
        in JsValue first,
        PreferredType hint = PreferredType.Default
    )
    {
        if (value.Tag != JsTag.Object)
            return value;
        int held = realm.Interpreter.HeldCount;
        realm.Interpreter.Hold(first);
        try
        {
            return ToPrimitive(realm, value, hint);
        }
        finally
        {
            realm.Interpreter.ReleaseTo(held);
        }
    }

    public static JsValue ToPrimitive(Realm realm, JsValue value, PreferredType hint = PreferredType.Default)
    {
        if (value.Tag != JsTag.Object)
            return value;
        JsObject obj = value.AsObject;
        JsValue exotic = obj.Get(realm.SymbolToPrimitive, value);
        if (!exotic.IsNullish)
        {
            if (exotic.ObjectOrNull is not JsFunction function)
                throw JsException.Type("Symbol.toPrimitive is not a function");
            string hintName = hint switch
            {
                PreferredType.Number => "number",
                PreferredType.String => "string",
                _ => "default",
            };
            JsValue result = function.CallHeld(value, [hintName]);
            if (result.IsObject)
                throw JsException.Type("Cannot convert object to primitive value");
            return result;
        }
        return OrdinaryToPrimitive(obj, hint);
    }

    public static JsValue OrdinaryToPrimitive(JsObject obj, PreferredType hint)
    {
        JsValue value = obj.AsValue();
        string first = hint == PreferredType.String ? "toString" : "valueOf";
        string second = hint == PreferredType.String ? "valueOf" : "toString";
        foreach (string name in (ReadOnlySpan<string>)[first, second])
        {
            if (obj.Get(name, value).ObjectOrNull is JsFunction method)
            {
                JsValue result = method.CallHeld(value, []);
                if (!result.IsObject)
                    return result;
            }
        }
        throw JsException.Type("Cannot convert object to primitive value");
    }

    public static int ToInt32(double value)
    {
        if (value is >= int.MinValue and <= int.MaxValue)
            return (int)value;
        if (!double.IsFinite(value))
            return 0;
        double truncated = Math.Truncate(value) % 4294967296.0;
        if (truncated < 0)
            truncated += 4294967296.0;
        return (int)(uint)truncated;
    }

    // Whole numbers without the C library's slow loop; a zero keeps the dividend's sign.
    public static double Remainder(double a, double b)
    {
        if (a is >= 0 and <= int.MaxValue && b is >= 1 and <= int.MaxValue)
        {
            int x = (int)a;
            int y = (int)b;
            if (x == a && y == b && !(a == 0 && double.IsNegative(a)))
                return x % y;
        }
        return a % b;
    }

    public static uint ToUint32(double value) => (uint)ToInt32(value);

    public static double ToIntegerOrInfinity(double value) =>
        double.IsNaN(value) ? 0
        : double.IsInfinity(value) ? value
        : Math.Truncate(value) + 0.0;

    // Equality.

    public static bool StrictEquals(in JsValue a, in JsValue b)
    {
        if (a.Tag == JsTag.Number && b.Tag == JsTag.Number)
            return a.Number == b.Number;
        if (a.Tag != b.Tag)
            return false;
        return a.Tag switch
        {
            JsTag.Boolean => a.Number == b.Number,
            JsTag.String => StringEquals(a, b),
            JsTag.Symbol or JsTag.Object => ReferenceEquals(a.Ref, b.Ref),
            JsTag.BigInt => a.AsBigInt == b.AsBigInt,
            _ => true,
        };
    }

    private static bool StringEquals(JsValue a, JsValue b)
    {
        if (ReferenceEquals(a.Ref, b.Ref))
            return true;
        if (a.StringLength != b.StringLength)
            return false;
        Heap.StepText(a.StringLength);
        return string.Equals(a.AsStringUnchecked, b.AsStringUnchecked, StringComparison.Ordinal);
    }

    public static bool LooseEquals(Realm realm, JsValue a, JsValue b)
    {
        while (true)
        {
            if (a.Tag == b.Tag)
                return StrictEquals(a, b);
            if (a.IsNullish && b.IsNullish)
                return true;
            if (a.IsNullish || b.IsNullish)
                return false;
            switch (a.Tag, b.Tag)
            {
                case (JsTag.Number, JsTag.String):
                    return a.Number == ParseNumber(b);
                case (JsTag.String, JsTag.Number):
                    return ParseNumber(a) == b.Number;
                case (JsTag.BigInt, JsTag.Number):
                    return JsBigInt.Compare(a.AsBigInt, b.Number) == 0;
                case (JsTag.Number, JsTag.BigInt):
                    return JsBigInt.Compare(b.AsBigInt, a.Number) == 0;
                case (JsTag.BigInt, JsTag.String):
                    return JsBigInt.Parse(b.AsStringUnchecked) is { } right && a.AsBigInt == right;
                case (JsTag.String, JsTag.BigInt):
                    return JsBigInt.Parse(a.AsStringUnchecked) is { } left && b.AsBigInt == left;
            }
            if (a.Tag == JsTag.Boolean)
            {
                a = a.Number;
                continue;
            }
            if (b.Tag == JsTag.Boolean)
            {
                b = b.Number;
                continue;
            }
            if (a.Tag == JsTag.Object && b.Tag is JsTag.Number or JsTag.String or JsTag.Symbol or JsTag.BigInt)
            {
                a = ToPrimitive(realm, a);
                continue;
            }
            if (b.Tag == JsTag.Object && a.Tag is JsTag.Number or JsTag.String or JsTag.Symbol or JsTag.BigInt)
            {
                b = ToPrimitive(realm, b);
                continue;
            }
            return false;
        }
    }

    public static bool SameValue(JsValue a, JsValue b) => a.Equals(b);

    public static bool SameValueZero(JsValue a, JsValue b) =>
        a.Tag == JsTag.Number && b.Tag == JsTag.Number
            ? a.Number == b.Number || (double.IsNaN(a.Number) && double.IsNaN(b.Number))
            : StrictEquals(a, b);

    // Operators.

    public static JsValue Add(Realm realm, JsValue a, JsValue b)
    {
        if (a.Tag == JsTag.Number && b.Tag == JsTag.Number)
            return a.Number + b.Number;
        if (a.Tag == JsTag.String && b.Tag == JsTag.String)
            return Concat(a, b);
        a = ToPrimitive(realm, a);
        b = SecondToPrimitive(realm, b, a);
        if (a.Tag == JsTag.String || b.Tag == JsTag.String)
            return Concat(ToStringValue(realm, a), ToStringValue(realm, b));
        if (a.Tag == JsTag.BigInt || b.Tag == JsTag.BigInt)
            return BigIntOperator(OpCode.Add, ToNumeric(realm, a), ToNumeric(realm, b));
        return ToNumber(realm, a) + ToNumber(realm, b);
    }

    // ToString that keeps a joined string in its parts.
    public static JsValue ToStringValue(Realm realm, JsValue value) => value.Tag == JsTag.String ? value : ToString(realm, value);

    // Joins two strings.
    public static JsValue Concat(JsValue a, JsValue b)
    {
        if (a.StringLength == 0)
            return b;
        if (b.StringLength == 0)
            return a;
        long length = (long)a.StringLength + b.StringLength;
        if (length > Realm.MaxStringLength)
            throw JsException.Range("Invalid string length");
        if (length >= JsRope.MinLength)
            return JsValue.From(new JsRope(a, b, (int)length));
        Heap.Allocate(Heap.StringBytes(length));
        return string.Concat(a.AsStringUnchecked, b.AsStringUnchecked);
    }

    // -x or ~x of a numeric.
    public static JsValue Sign(JsValue numeric, bool negates) =>
        numeric.Tag == JsTag.BigInt ? JsBigInt.From(negates ? -numeric.AsBigInt : -numeric.AsBigInt - 1)
        : negates ? -numeric.Number
        : ~ToInt32(numeric.Number);

    public static double Exponent(double x, double y)
    {
        if (double.IsNaN(y))
            return double.NaN;
        if (y == 0)
            return 1;
        if ((x == 1 || x == -1) && double.IsInfinity(y))
            return double.NaN;
        return Math.Pow(x, y);
    }

    // IsLessThan: true, false, or null for undefined (a NaN on either side).
    public static bool? LessThan(Realm realm, JsValue a, JsValue b, bool leftFirst)
    {
        JsValue px;
        JsValue py;
        if (leftFirst)
        {
            px = ToPrimitive(realm, a, PreferredType.Number);
            py = SecondToPrimitive(realm, b, px, PreferredType.Number);
        }
        else
        {
            py = ToPrimitive(realm, b, PreferredType.Number);
            px = SecondToPrimitive(realm, a, py, PreferredType.Number);
        }
        if (px.Tag == JsTag.String && py.Tag == JsTag.String)
        {
            Heap.StepText(Math.Min(px.StringLength, py.StringLength));
            return string.CompareOrdinal(px.AsStringUnchecked, py.AsStringUnchecked) < 0;
        }
        if (px.Tag == JsTag.BigInt || py.Tag == JsTag.BigInt)
            return Compare(px, py) is { } order ? order < 0 : null;
        double nx = ToNumber(realm, px);
        double ny = ToNumber(realm, py);
        if (double.IsNaN(nx) || double.IsNaN(ny))
            return null;
        return nx < ny;
    }

    // Orders two primitives of which at least one is a BigInt; null when one is no number.
    private static int? Compare(JsValue a, JsValue b)
    {
        if (a.Tag != JsTag.BigInt)
            return -Compare(b, a);
        if (b.Tag == JsTag.BigInt)
            return a.AsBigInt.CompareTo(b.AsBigInt);
        if (b.Tag != JsTag.String)
            return JsBigInt.Compare(a.AsBigInt, PrimitiveToNumber(b));
        return JsBigInt.Parse(b.AsStringUnchecked) is { } value ? a.AsBigInt.CompareTo(value) : null;
    }

    public static string TypeOf(JsValue value) =>
        value.Tag switch
        {
            JsTag.Null => "object",
            JsTag.Boolean => "boolean",
            JsTag.Number => "number",
            JsTag.String => "string",
            JsTag.Symbol => "symbol",
            JsTag.BigInt => "bigint",
            JsTag.Object => value.AsObject.IsCallable ? "function" : "object",
            _ => "undefined",
        };

    public static bool InstanceOf(Realm realm, JsValue value, JsValue target)
    {
        if (target.ObjectOrNull is not { } constructor)
            throw JsException.Type("Right-hand side of 'instanceof' is not an object");
        JsValue hasInstance = constructor.Get(realm.SymbolHasInstance, target);
        // What every function inherits, without calling it.
        if (ReferenceEquals(hasInstance.Ref, realm.FunctionHasInstance))
            return OrdinaryHasInstance(realm, constructor, value);
        if (!hasInstance.IsNullish)
        {
            if (hasInstance.ObjectOrNull is not JsFunction method)
                throw JsException.Type("Symbol.hasInstance is not a function");
            return ToBoolean(method.Call(target, [value]));
        }
        if (constructor is not JsFunction)
            throw JsException.Type("Right-hand side of 'instanceof' is not callable");
        return OrdinaryHasInstance(realm, constructor, value);
    }

    public static bool OrdinaryHasInstance(Realm realm, JsObject constructor, JsValue value)
    {
        if (constructor is not JsFunction)
            return false;
        if (constructor is BoundFunction bound)
            return InstanceOf(realm, value, bound.Target.AsValue());
        if (value.ObjectOrNull is not { } obj)
            return false;
        JsValue inherited = constructor.Get("prototype");
        if (inherited.ObjectOrNull is not { } prototype)
            throw JsException.Type($"Function has non-object prototype '{Describe(inherited)}' in instanceof check");
        int hops = 0;
        for (JsObject? p = obj.PrototypeNow(); p is not null; p = p.Next(ref hops))
        {
            if (ReferenceEquals(p, prototype))
                return true;
        }
        return false;
    }

    // Property access on any value, with a primitive's prototype standing in for an object.

    public static JsValue GetValue(Realm realm, JsValue target, in PropertyKey key)
    {
        switch (target.Tag)
        {
            case JsTag.Object:
                return target.AsObject.Get(key, target);
            case JsTag.String:
                if (!key.IsSymbol)
                {
                    if (key.Name == "length")
                        return target.StringLength;
                    if (key.TryGetIndex(out uint index))
                        return index < target.StringLength ? target.AsStringUnchecked[(int)index].ToString() : JsValue.Undefined;
                }
                return realm.StringPrototype.Get(key, target);
            case JsTag.Number:
                return realm.NumberPrototype.Get(key, target);
            case JsTag.Boolean:
                return realm.BooleanPrototype.Get(key, target);
            case JsTag.Symbol:
                return realm.SymbolPrototype.Get(key, target);
            case JsTag.BigInt:
                return realm.BigIntPrototype.Get(key, target);
            default:
                throw JsException.Type(
                    $"Cannot read properties of {(target.IsNull ? "null" : "undefined")} (reading '{KeyText(key)}')"
                );
        }
    }

    public static void SetValue(Realm realm, JsValue target, in PropertyKey key, JsValue value, bool strict)
    {
        JsObject obj;
        switch (target.Tag)
        {
            case JsTag.Object:
                obj = target.AsObject;
                if (value.IsObject && obj is JsArray && !key.IsSymbol && key.Name == "length")
                    value = ToNumber(realm, value);
                break;
            case JsTag.Undefined or JsTag.Null:
                throw JsException.Type(
                    $"Cannot set properties of {(target.IsNull ? "null" : "undefined")} (setting '{KeyText(key)}')"
                );
            default:
                obj = ToObject(realm, target);
                break;
        }
        if (obj.Set(key, value, target) || !strict)
            return;
        if (target.Tag == JsTag.String && obj.HasOwnProperty(key))
            throw JsException.Type($"Cannot assign to read only property '{KeyText(key)}' of string '{Describe(target)}'");
        if (target.Tag != JsTag.Object)
            throw JsException.Type($"Cannot create property '{KeyText(key)}' on {TypeOf(target)} '{Describe(target)}'");
        throw RefusedAssignment(obj, key);
    }

    public static JsException RefusedAssignment(JsObject obj, in PropertyKey key)
    {
        string name = DescribeOwner(obj);
        if (obj is ModuleNamespace module && module.Has(key))
            return JsException.Type($"Cannot assign to read only property '{KeyText(key)}' of object '{name}'");
        int hops = 0;
        for (JsObject? o = obj; o is not null; o = o.Next(ref hops))
        {
            if (o.IsProxy)
                return JsException.Type($"'set' on proxy: trap returned falsish for property '{KeyText(key)}'");
            if (!o.TryGetOwnProperty(key, out PropertyDescriptor descriptor))
                continue;
            if (descriptor.Writable)
            {
                // An array's length, which stopped at an element that cannot be deleted, or an inherited property.
                if (ReferenceEquals(o, obj) && obj is JsArray array)
                    return RefusedDeletion(obj, NumberFormatter.ToString(array.Length - 1));
                break;
            }
            return descriptor.IsAccessor
                ? JsException.Type($"Cannot set property {KeyText(key)} of {name} which has only a getter")
                : JsException.Type($"Cannot assign to read only property '{KeyText(key)}' of object '{name}'");
        }
        return JsException.Type($"Cannot add property {KeyText(key)}, object is not extensible");
    }

    public static JsException RefusedDeletion(JsObject obj, in PropertyKey key) =>
        JsException.Type(
            obj.IsProxy
                ? $"'deleteProperty' on proxy: trap returned falsish for property '{KeyText(key)}'"
                : $"Cannot delete property '{KeyText(key)}' of {DescribeOwner(obj)}"
        );

    private static string DescribeOwner(JsObject obj) =>
        obj switch
        {
            JsArray => "[object Array]",
            ModuleNamespace => "[object Module]",
            _ => Describe(obj.AsValue()),
        };

    // LengthOfArrayLike: at most 2^53 - 1.
    public static long LengthOf(Realm realm, JsObject obj)
    {
        double length = ToIntegerOrInfinity(ToNumber(realm, obj.Get("length")));
        return (long)Math.Clamp(length, 0, 9007199254740991);
    }

    // CopyDataProperties: the source's own enumerable properties, read through its getters, but the excluded ones.
    public static void CopyProperties(Realm realm, JsObject target, JsValue source, HashSet<PropertyKey>? excluded = null)
    {
        if (source.IsNullish)
            return;
        JsObject from = ToObject(realm, source);
        if (target.TryCopyFrom(from, excluded))
            return;
        var keys = new List<PropertyKey>();
        from.CollectOwnKeys(keys);
        foreach (PropertyKey key in keys)
        {
            Heap.Step();
            if (excluded?.Contains(key) == true)
                continue;
            if (from.TryGetOwnProperty(key, out PropertyDescriptor descriptor) && descriptor.Enumerable)
                target.CreateDataProperty(key, from.Get(key));
        }
    }

    // A value as an error message shows it, without running script: an object by its constructor's name.
    public static string Describe(JsValue value) =>
        value.ObjectOrNull is not { } obj ? Shortened(value.ToString())
        : obj is JsFunction ? "function"
        : $"#<{ConstructorName(obj) ?? obj.Class}>";

    // A value as the errors of built-ins show what they were given: its type, and a primitive's text.
    public static string DescribeTyped(JsValue value) =>
        value.Tag switch
        {
            JsTag.Undefined => "undefined",
            JsTag.Symbol or JsTag.Object => TypeOf(value),
            JsTag.String => $"string \"{Describe(value)}\"",
            _ => $"{TypeOf(value)} {Describe(value)}",
        };

    private static string? ConstructorName(JsObject obj)
    {
        int hops = 0;
        for (JsObject? o = obj; o is not null; o = o.Next(ref hops))
        {
            // A message calls no traps, nor a class that may refuse a name.
            if (o.IsProxy)
                return "Object";
            if (!o.TryGetStored("constructor", out PropertyDescriptor constructor))
                continue;
            return
                constructor.Value.ObjectOrNull is JsFunction function
                && function.TryGetStored("name", out PropertyDescriptor name)
                && name.Value.IsString
                && name.Value.StringLength is > 0 and <= 80
                ? name.Value.AsStringUnchecked
                : null;
        }
        return null;
    }

    public static string KeyText(in PropertyKey key) => Shortened(key.IsSymbol ? key.Symbol.ToString() : key.Name);

    // A message shows the start of a long text, so making one stays cheap whatever the script passes.
    public static string Shortened(string text) => text.Length <= 200 ? text : $"{text.AsSpan(0, 200)}…";
}
