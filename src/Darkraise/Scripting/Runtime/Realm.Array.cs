using System.Text;

namespace Darkraise.Scripting.Runtime;

// Array and its prototype. Every method works on any object with a length, as the standard has it; an ordinary dense
// array takes the short way through its list.
internal sealed partial class Realm
{
    private const long MaxLength = 9007199254740991;

    private NativeFunction? _arrayConstructor;

    // The arrays being joined: one that holds itself joins to nothing in there.
    private readonly HashSet<JsObject> _joining = new(ReferenceEqualityComparer.Instance);

    private delegate JsValue ArrayCall(Realm realm, JsObject array, ReadOnlySpan<JsValue> arguments);

    private static readonly string[] UnscopableNames =
    [
        "at",
        "copyWithin",
        "entries",
        "fill",
        "find",
        "findIndex",
        "findLast",
        "findLastIndex",
        "flat",
        "flatMap",
        "includes",
        "keys",
        "toReversed",
        "toSorted",
        "toSpliced",
        "values",
    ];

    private void AddArray()
    {
        _arrayConstructor = Constructor(
            "Array",
            1,
            ArrayPrototype,
            static (realm, _, arguments) => NewArray(realm, arguments, null),
            static (realm, arguments, newTarget) => NewArray(realm, arguments, newTarget)
        );
        Method(_arrayConstructor, "from", 1, ArrayFrom);
        Method(_arrayConstructor, "isArray", 1, static (_, _, arguments) => IProxy.IsArray(Argument(arguments, 0).ObjectOrNull));
        Method(_arrayConstructor, "of", 0, ArrayOf);
        Accessor(_arrayConstructor, SymbolSpecies, "[Symbol.species]", static (_, self, _) => self);

        var unscopables = new JsObject(null);
        foreach (string name in UnscopableNames)
            unscopables.Add(name, true);
        ArrayPrototype.Add(SymbolUnscopables, unscopables.AsValue(), PropertyFlags.Configurable);

        ArrayMethod("at", 1, At);
        ArrayMethod("concat", 1, Concat);
        ArrayMethod("copyWithin", 2, CopyWithin);
        ArrayMethod("every", 1, Every);
        ArrayMethod("fill", 1, Fill);
        ArrayMethod("filter", 1, Filter);
        ArrayMethod("find", 1, static (realm, array, arguments) => Find(realm, array, arguments, last: false).Value);
        ArrayMethod("findIndex", 1, static (realm, array, arguments) => Find(realm, array, arguments, last: false).Index);
        ArrayMethod("findLast", 1, static (realm, array, arguments) => Find(realm, array, arguments, last: true).Value);
        ArrayMethod("findLastIndex", 1, static (realm, array, arguments) => Find(realm, array, arguments, last: true).Index);
        ArrayMethod("flat", 0, Flat);
        ArrayMethod("flatMap", 1, FlatMap);
        ArrayMethod("forEach", 1, ForEach);
        ArrayMethod("includes", 1, Includes);
        ArrayMethod("indexOf", 1, IndexOf);
        ArrayMethod("join", 1, static (realm, array, arguments) => Join(realm, array, Argument(arguments, 0)));
        ArrayMethod("lastIndexOf", 1, LastIndexOf);
        ArrayMethod("map", 1, Map);
        ArrayMethod("pop", 0, Pop);
        Method(
            ArrayPrototype,
            "push",
            1,
            static (realm, self, arguments) =>
                self.Ref is JsArray array && array.TrySplice(array.Length, 0, arguments) ? array.Length
                : self.IsNullish ? throw JsException.Type("Array.prototype.push called on null or undefined")
                : Push(realm, Operations.ToObject(realm, self), arguments)
        );
        ArrayMethod("reduce", 1, static (realm, array, arguments) => Reduce(realm, array, arguments, right: false));
        ArrayMethod("reduceRight", 1, static (realm, array, arguments) => Reduce(realm, array, arguments, right: true));
        ArrayMethod("reverse", 0, Reverse);
        ArrayMethod("shift", 0, Shift);
        ArrayMethod("slice", 2, Slice);
        ArrayMethod("some", 1, Some);
        ArrayMethod("sort", 1, Sort);
        ArrayMethod("splice", 2, Splice);
        ArrayMethod("toLocaleString", 0, static (realm, array, _) => Join(realm, array, ",", locale: true));
        ArrayMethod("toReversed", 0, ToReversed);
        ArrayMethod("toSorted", 1, ToSorted);
        ArrayMethod("toSpliced", 2, ToSpliced);
        ArrayMethod(
            "toString",
            0,
            static (realm, array, _) =>
                array.Get("join").ObjectOrNull is JsFunction join
                    ? join.Call(array.AsValue(), [])
                    : ObjectToString(realm, array.AsValue())
        );
        ArrayMethod("unshift", 1, Unshift);
        ArrayMethod("with", 2, With);
    }

    private NativeFunction ArrayMethod(string name, int length, ArrayCall call) =>
        Method(
            ArrayPrototype,
            name,
            length,
            (realm, self, arguments) =>
                self.IsNullish
                    ? throw JsException.Type($"Array.prototype.{name} called on null or undefined")
                    : call(realm, Operations.ToObject(realm, self), arguments)
        );

    // Construction.

    private static JsValue NewArray(Realm realm, ReadOnlySpan<JsValue> arguments, JsObject? newTarget)
    {
        JsObject prototype = PrototypeFor(newTarget, realm.ArrayPrototype);
        if (arguments.Length != 1 || !arguments[0].IsNumber)
            return new JsArray(prototype, arguments.ToArray()).AsValue();
        double length = arguments[0].Number;
        if (length != Operations.ToUint32(length))
            throw JsException.Range("Invalid array length");
        return ArrayOfLength(prototype, (long)length).AsValue();
    }

    private static JsArray ArrayOfLength(JsObject prototype, long length, int capacity = 0)
    {
        var array = new JsArray(prototype, capacity);
        array.DefineOwnProperty("length", PropertyDescriptor.ValueOnly(length));
        return array;
    }

    // ArraySpeciesCreate: an array of the class the source's constructor names. `capacity` is how many elements the
    // caller knows are coming.
    private static JsObject ArrayLike(Realm realm, JsObject source, long length, int capacity = 0)
    {
        if (IProxy.IsArray(source))
        {
            JsValue constructor = source.Get("constructor");
            if (IsArrayOfAnother(realm, constructor))
                constructor = JsValue.Undefined;
            if (constructor.ObjectOrNull is { } named)
            {
                constructor = named.Get(realm.SymbolSpecies);
                if (constructor.IsNull)
                    constructor = JsValue.Undefined;
            }
            if (!constructor.IsUndefined && !ReferenceEquals(constructor.Ref, realm._arrayConstructor))
            {
                return constructor.ObjectOrNull is JsFunction { IsConstructor: true } species
                    ? species.Construct([length], species).AsObject
                    : throw JsException.Type("object.constructor[Symbol.species] is not a constructor");
            }
        }
        return ArrayOfLength(realm.ArrayPrototype, length, capacity);
    }

    // The Array of another realm, in whose place the one of this realm makes the array.
    private static bool IsArrayOfAnother(Realm realm, JsValue constructor) =>
        constructor.ObjectOrNull is NativeFunction { Realm: var other } named
        && !ReferenceEquals(other, realm)
        && ReferenceEquals(named, other._arrayConstructor);

    // What Array.from and Array.of fill: an array, or an object of the constructor they are called on.
    private static JsObject ConstructedBy(Realm realm, JsValue constructor, long? length)
    {
        if (constructor.ObjectOrNull is JsFunction { IsConstructor: true } function)
            return function.Construct(length is { } known ? [known] : [], function).AsObject;
        return ArrayOfLength(realm.ArrayPrototype, length ?? 0);
    }

    private static JsValue ArrayFrom(Realm realm, JsValue self, ReadOnlySpan<JsValue> arguments)
    {
        JsValue items = Argument(arguments, 0);
        JsFunction? map = Argument(arguments, 1).IsUndefined ? null : Callback(arguments, 1);
        JsValue mapThis = Argument(arguments, 2);
        if (items.IsNullish)
            throw IteratorRecord.NotIterable(items, default, IterableUse.Argument);
        JsValue method = Operations.GetValue(realm, items, realm.SymbolIterator);
        JsObject result;
        long index = 0;
        if (!method.IsNullish)
        {
            if (method.ObjectOrNull is not JsFunction iterate)
                throw IteratorRecord.NotIterable(items, default, IterableUse.Argument);
            result = ConstructedBy(realm, self, null);
            IteratorRecord
                .From(realm, items, iterate)
                .ForEach(item =>
                {
                    DefineAt(result, index, map is null ? item : map.Call(mapThis, [item, index]));
                    index++;
                });
        }
        else
        {
            JsObject source = Operations.ToObject(realm, items);
            long length = Operations.LengthOf(realm, source);
            result = ConstructedBy(realm, self, length);
            for (; index < length; index++)
            {
                JsValue item = ElementAt(source, index);
                DefineAt(result, index, map is null ? item : map.Call(mapThis, [item, index]));
            }
        }
        SetLength(result, index);
        return result.AsValue();
    }

    private static JsValue ArrayOf(Realm realm, JsValue self, ReadOnlySpan<JsValue> arguments)
    {
        JsObject result = ConstructedBy(realm, self, arguments.Length);
        for (int i = 0; i < arguments.Length; i++)
            DefineAt(result, i, arguments[i]);
        SetLength(result, arguments.Length);
        return result.AsValue();
    }

    // Elements. Each read counts as a step, so a loop over them needs no count of its own.

    private static PropertyKey IndexKey(long index) => new(NumberFormatter.ToString(index));

    private static JsValue ElementAt(JsObject obj, long index)
    {
        Heap.Step();
        return obj is JsArray array && index < uint.MaxValue && array.TryGetDense((uint)index, out JsValue value) ? value
            : obj is JsTypedArray typed ? typed.At(index)
            : obj is JsArguments arguments && index < uint.MaxValue && arguments.TryGetWhole((uint)index, out value) ? value
            : obj.Get(IndexKey(index));
    }

    // An element that is there: false for a hole.
    private static bool TryElementAt(JsObject obj, long index, out JsValue value)
    {
        Heap.Step();
        if (obj is JsArray array && index < uint.MaxValue && array.TryGetDense((uint)index, out value))
            return true;
        if (obj is JsTypedArray typed)
        {
            value = typed.At(index);
            return index < typed.Length;
        }
        if (obj is JsArguments arguments && index < uint.MaxValue && arguments.TryGetWhole((uint)index, out value))
            return true;
        PropertyKey key = IndexKey(index);
        bool found = obj.HasProperty(key);
        value = found ? obj.Get(key) : default;
        return found;
    }

    // Set with an error when it is refused.
    private static void SetAt(JsObject obj, long index, JsValue value)
    {
        if (obj is JsArray array && index < uint.MaxValue && array.TrySetElement((uint)index, value))
            return;
        if (obj is JsTypedArray typed)
        {
            typed.SetAt(index, value);
            return;
        }
        SetOwn(obj, IndexKey(index), value);
    }

    private static void SetOwn(JsObject obj, in PropertyKey key, JsValue value)
    {
        if (!obj.Set(key, value, obj.AsValue()))
            throw Operations.RefusedAssignment(obj, key);
    }

    private static void SetLength(JsObject obj, long length) => SetOwn(obj, "length", length);

    // CreateDataProperty with an error when it is refused.
    private static void DefineAt(JsObject obj, long index, JsValue value)
    {
        if (obj is JsArray array && index < uint.MaxValue && array.TryDefineDense((uint)index, value))
            return;
        Define(obj, IndexKey(index), PropertyDescriptor.Data(value));
    }

    private static void DeleteAt(JsObject obj, long index)
    {
        Heap.Step();
        PropertyKey key = IndexKey(index);
        if (!obj.Delete(key))
            throw Operations.RefusedDeletion(obj, key);
    }

    // Moves an element, or the hole in its place.
    private static void Move(JsObject obj, long from, long to)
    {
        if (TryElementAt(obj, from, out JsValue value))
            SetAt(obj, to, value);
        else
            DeleteAt(obj, to);
    }

    // An index argument: counted from the end when negative, and held to the length.
    private static long Position(Realm realm, ReadOnlySpan<JsValue> arguments, int argument, long length, long missing)
    {
        JsValue value = Argument(arguments, argument);
        if (value.IsUndefined)
            return missing;
        double index = Operations.ToIntegerOrInfinity(Operations.ToNumber(realm, value));
        return (long)(index < 0 ? Math.Max(length + index, 0) : Math.Min(index, length));
    }

    private static int CapacityFor(JsObject source, long length) =>
        source is JsArray array ? (int)Math.Min(array.DenseCount, length) : 0;

    // Methods that call a function for each element.

    private static JsValue ForEach(Realm realm, JsObject array, ReadOnlySpan<JsValue> arguments)
    {
        long length = Operations.LengthOf(realm, array);
        JsFunction callback = Callback(arguments);
        JsValue self = Argument(arguments, 1);
        for (long i = 0; i < length; i++)
        {
            if (TryElementAt(array, i, out JsValue value))
                callback.Call(self, [value, i, array.AsValue()]);
        }
        return JsValue.Undefined;
    }

    private static JsValue Map(Realm realm, JsObject array, ReadOnlySpan<JsValue> arguments)
    {
        long length = Operations.LengthOf(realm, array);
        JsFunction callback = Callback(arguments);
        JsValue self = Argument(arguments, 1);
        JsObject result = ArrayLike(realm, array, length, CapacityFor(array, length));
        for (long i = 0; i < length; i++)
        {
            if (TryElementAt(array, i, out JsValue value))
                DefineAt(result, i, callback.Call(self, [value, i, array.AsValue()]));
        }
        return result.AsValue();
    }

    private static JsValue Filter(Realm realm, JsObject array, ReadOnlySpan<JsValue> arguments)
    {
        long length = Operations.LengthOf(realm, array);
        JsFunction callback = Callback(arguments);
        JsValue self = Argument(arguments, 1);
        JsObject result = ArrayLike(realm, array, 0);
        long kept = 0;
        for (long i = 0; i < length; i++)
        {
            if (!TryElementAt(array, i, out JsValue value))
                continue;
            if (Operations.ToBoolean(callback.Call(self, [value, i, array.AsValue()])))
                DefineAt(result, kept++, value);
        }
        return result.AsValue();
    }

    private static JsValue Some(Realm realm, JsObject array, ReadOnlySpan<JsValue> arguments) =>
        AnyGives(realm, array, arguments, true);

    private static JsValue Every(Realm realm, JsObject array, ReadOnlySpan<JsValue> arguments) =>
        !AnyGives(realm, array, arguments, false);

    private static bool AnyGives(Realm realm, JsObject array, ReadOnlySpan<JsValue> arguments, bool wanted)
    {
        long length = Operations.LengthOf(realm, array);
        JsFunction callback = Callback(arguments);
        JsValue self = Argument(arguments, 1);
        for (long i = 0; i < length; i++)
        {
            if (
                TryElementAt(array, i, out JsValue value)
                && Operations.ToBoolean(callback.Call(self, [value, i, array.AsValue()])) == wanted
            )
                return true;
        }
        return false;
    }

    private static (JsValue Value, JsValue Index) Find(Realm realm, JsObject array, ReadOnlySpan<JsValue> arguments, bool last)
    {
        long length = Operations.LengthOf(realm, array);
        JsFunction callback = Callback(arguments);
        JsValue self = Argument(arguments, 1);
        for (long n = 0; n < length; n++)
        {
            long i = last ? length - 1 - n : n;
            JsValue value = ElementAt(array, i);
            if (Operations.ToBoolean(callback.Call(self, [value, i, array.AsValue()])))
                return (value, i);
        }
        return (JsValue.Undefined, -1);
    }

    private static JsValue Reduce(Realm realm, JsObject array, ReadOnlySpan<JsValue> arguments, bool right)
    {
        long length = Operations.LengthOf(realm, array);
        JsFunction callback = Callback(arguments);
        bool started = arguments.Length > 1;
        JsValue result = Argument(arguments, 1);
        for (long n = 0; n < length; n++)
        {
            long i = right ? length - 1 - n : n;
            if (!TryElementAt(array, i, out JsValue value))
                continue;
            result = started ? callback.Call(JsValue.Undefined, [result, value, i, array.AsValue()]) : value;
            started = true;
        }
        return started ? result : throw JsException.Type("Reduce of empty array with no initial value");
    }

    private static JsValue FlatMap(Realm realm, JsObject array, ReadOnlySpan<JsValue> arguments)
    {
        long length = Operations.LengthOf(realm, array);
        JsFunction callback = Callback(arguments);
        JsObject result = ArrayLike(realm, array, 0);
        Flatten(realm, result, array, length, 0, 1, callback, Argument(arguments, 1));
        return result.AsValue();
    }

    private static JsValue Flat(Realm realm, JsObject array, ReadOnlySpan<JsValue> arguments)
    {
        long length = Operations.LengthOf(realm, array);
        JsValue depth = Argument(arguments, 0);
        double levels = depth.IsUndefined ? 1 : Operations.ToIntegerOrInfinity(Operations.ToNumber(realm, depth));
        JsObject result = ArrayLike(realm, array, 0);
        Flatten(realm, result, array, length, 0, levels, null, default);
        return result.AsValue();
    }

    // FlattenIntoArray: gives the index behind the last element it wrote.
    private static long Flatten(
        Realm realm,
        JsObject result,
        JsObject source,
        long length,
        long next,
        double depth,
        JsFunction? map,
        JsValue mapThis
    )
    {
        Interpreter.EnsureStack();
        for (long i = 0; i < length; i++)
        {
            if (!TryElementAt(source, i, out JsValue value))
                continue;
            if (map is not null)
                value = map.Call(mapThis, [value, i, source.AsValue()]);
            if (depth > 0 && value.ObjectOrNull is { } inner && IProxy.IsArray(inner))
                next = Flatten(realm, result, inner, Operations.LengthOf(realm, inner), next, depth - 1, null, default);
            else
                DefineAt(result, next++, value);
        }
        return next;
    }

    // Searches.

    private static JsValue At(Realm realm, JsObject array, ReadOnlySpan<JsValue> arguments)
    {
        long length = Operations.LengthOf(realm, array);
        double index = Operations.ToIntegerOrInfinity(Operations.ToNumber(realm, Argument(arguments, 0)));
        if (index < 0)
            index += length;
        return index >= 0 && index < length ? ElementAt(array, (long)index) : JsValue.Undefined;
    }

    private static JsValue Includes(Realm realm, JsObject array, ReadOnlySpan<JsValue> arguments)
    {
        long length = Operations.LengthOf(realm, array);
        JsValue wanted = Argument(arguments, 0);
        if (length == 0)
            return false;
        for (long i = Position(realm, arguments, 1, length, 0); i < length; i++)
        {
            if (Operations.SameValueZero(ElementAt(array, i), wanted))
                return true;
        }
        return false;
    }

    private static JsValue IndexOf(Realm realm, JsObject array, ReadOnlySpan<JsValue> arguments)
    {
        long length = Operations.LengthOf(realm, array);
        JsValue wanted = Argument(arguments, 0);
        if (length == 0)
            return -1;
        for (long i = Position(realm, arguments, 1, length, 0); i < length; i++)
        {
            if (TryElementAt(array, i, out JsValue value) && Operations.StrictEquals(value, wanted))
                return i;
        }
        return -1;
    }

    private static JsValue LastIndexOf(Realm realm, JsObject array, ReadOnlySpan<JsValue> arguments)
    {
        long length = Operations.LengthOf(realm, array);
        JsValue wanted = Argument(arguments, 0);
        if (length == 0)
            return -1;
        // A start given as undefined is 0, not the end.
        double start = arguments.Length > 1 ? Operations.ToIntegerOrInfinity(Operations.ToNumber(realm, arguments[1])) : length;
        if (start < 0)
            start += length;
        for (long i = (long)Math.Clamp(start, -1, length - 1); i >= 0; i--)
        {
            if (TryElementAt(array, i, out JsValue value) && Operations.StrictEquals(value, wanted))
                return i;
        }
        return -1;
    }

    // Methods that change the array.

    private static JsValue Push(Realm realm, JsObject array, ReadOnlySpan<JsValue> arguments)
    {
        long length = Operations.LengthOf(realm, array);
        CheckLength(length, arguments.Length);
        foreach (JsValue argument in arguments)
            SetAt(array, length++, argument);
        SetLength(array, length);
        return length;
    }

    private static JsValue Pop(Realm realm, JsObject array, ReadOnlySpan<JsValue> arguments)
    {
        long length = Operations.LengthOf(realm, array);
        if (length == 0)
        {
            SetLength(array, 0);
            return JsValue.Undefined;
        }
        JsValue value = ElementAt(array, length - 1);
        if (array is JsArray dense && length == dense.Length && dense.TrySplice(dense.Length - 1, 1, []))
            return value;
        DeleteAt(array, length - 1);
        SetLength(array, length - 1);
        return value;
    }

    private static JsValue Shift(Realm realm, JsObject array, ReadOnlySpan<JsValue> arguments)
    {
        long length = Operations.LengthOf(realm, array);
        if (length == 0)
        {
            SetLength(array, 0);
            return JsValue.Undefined;
        }
        JsValue value = ElementAt(array, 0);
        if (array is JsArray { Length: > 0 } dense && dense.TrySplice(0, 1, []))
            return value;
        for (long i = 1; i < length; i++)
            Move(array, i, i - 1);
        DeleteAt(array, length - 1);
        SetLength(array, length - 1);
        return value;
    }

    private static JsValue Unshift(Realm realm, JsObject array, ReadOnlySpan<JsValue> arguments)
    {
        if (array is JsArray dense && dense.TrySplice(0, 0, arguments))
            return dense.Length;
        long length = Operations.LengthOf(realm, array);
        if (arguments.Length > 0)
        {
            CheckLength(length, arguments.Length);
            for (long i = length - 1; i >= 0; i--)
                Move(array, i, i + arguments.Length);
            for (int i = 0; i < arguments.Length; i++)
                SetAt(array, i, arguments[i]);
        }
        SetLength(array, length + arguments.Length);
        return length + arguments.Length;
    }

    private static void CheckLength(long length, long added)
    {
        if (length + added > MaxLength)
        {
            throw JsException.Type(
                $"Pushing {added} elements on an array-like of length {length} is disallowed, as the total surpasses 2**53-1"
            );
        }
    }

    private static JsValue Splice(Realm realm, JsObject array, ReadOnlySpan<JsValue> arguments)
    {
        (long length, long start, long removed) = SpliceRange(realm, array, arguments);
        ReadOnlySpan<JsValue> items = arguments.Length > 2 ? arguments[2..] : [];
        CheckLength(length - removed, items.Length);
        JsObject result = ArrayLike(realm, array, removed, CapacityFor(array, removed));
        for (long i = 0; i < removed; i++)
        {
            if (TryElementAt(array, start + i, out JsValue value))
                DefineAt(result, i, value);
        }
        SetLength(result, removed);
        // Making the result can run script, which can change the array.
        if (array is JsArray dense && dense.Length == length && dense.TrySplice((uint)start, (uint)removed, items))
            return result.AsValue();
        if (items.Length < removed)
        {
            for (long i = start; i < length - removed; i++)
                Move(array, i + removed, i + items.Length);
            for (long i = length; i > length - removed + items.Length; i--)
                DeleteAt(array, i - 1);
        }
        else if (items.Length > removed)
        {
            for (long i = length - removed; i > start; i--)
                Move(array, i + removed - 1, i + items.Length - 1);
        }
        for (int i = 0; i < items.Length; i++)
            SetAt(array, start + i, items[i]);
        SetLength(array, length - removed + items.Length);
        return result.AsValue();
    }

    private static (long Length, long Start, long Removed) SpliceRange(
        Realm realm,
        JsObject array,
        ReadOnlySpan<JsValue> arguments
    )
    {
        long length = Operations.LengthOf(realm, array);
        long start = Position(realm, arguments, 0, length, 0);
        if (arguments.Length < 2)
            return (length, start, arguments.Length == 0 ? 0 : length - start);
        double removed = Operations.ToIntegerOrInfinity(Operations.ToNumber(realm, arguments[1]));
        return (length, start, (long)Math.Clamp(removed, 0, length - start));
    }

    private static JsValue Reverse(Realm realm, JsObject array, ReadOnlySpan<JsValue> arguments)
    {
        long length = Operations.LengthOf(realm, array);
        for (long lower = 0; lower < length / 2; lower++)
        {
            long upper = length - 1 - lower;
            bool hasLower = TryElementAt(array, lower, out JsValue low);
            bool hasUpper = TryElementAt(array, upper, out JsValue high);
            if (hasUpper)
                SetAt(array, lower, high);
            else if (hasLower)
                DeleteAt(array, lower);
            if (hasLower)
                SetAt(array, upper, low);
            else if (hasUpper)
                DeleteAt(array, upper);
        }
        return array.AsValue();
    }

    private static JsValue Fill(Realm realm, JsObject array, ReadOnlySpan<JsValue> arguments)
    {
        long length = Operations.LengthOf(realm, array);
        JsValue value = Argument(arguments, 0);
        long start = Position(realm, arguments, 1, length, 0);
        long end = Position(realm, arguments, 2, length, length);
        for (long i = start; i < end; i++)
        {
            Heap.Step();
            SetAt(array, i, value);
        }
        return array.AsValue();
    }

    private static JsValue CopyWithin(Realm realm, JsObject array, ReadOnlySpan<JsValue> arguments)
    {
        long length = Operations.LengthOf(realm, array);
        long to = Position(realm, arguments, 0, length, 0);
        long from = Position(realm, arguments, 1, length, 0);
        long end = Position(realm, arguments, 2, length, length);
        long count = Math.Min(end - from, length - to);
        // Overlapping ranges are copied from the end that is not overwritten first.
        bool backwards = from < to && to < from + count;
        for (long n = 0; n < count; n++)
        {
            long i = backwards ? count - 1 - n : n;
            Move(array, from + i, to + i);
        }
        return array.AsValue();
    }

    private static JsValue Sort(Realm realm, JsObject array, ReadOnlySpan<JsValue> arguments)
    {
        JsFunction? compare = Comparison(arguments);
        long length = Operations.LengthOf(realm, array);
        // As V8 does: a frozen array of one element is no error.
        if (length < 2)
            return array.AsValue();
        var sorter = new ArraySorter(realm, compare);
        for (long i = 0; i < length; i++)
        {
            if (TryElementAt(array, i, out JsValue value))
                sorter.Add(value);
        }
        long next = 0;
        foreach (JsValue value in sorter.Sorted())
        {
            Heap.Step();
            SetAt(array, next++, value);
        }
        // The holes end up behind everything else.
        for (; next < length; next++)
            DeleteAt(array, next);
        return array.AsValue();
    }

    private static JsFunction? Comparison(ReadOnlySpan<JsValue> arguments)
    {
        JsValue compare = Argument(arguments, 0);
        return compare.IsUndefined ? null
            : compare.ObjectOrNull is JsFunction function ? function
            : throw JsException.Type(
                $"The comparison function must be either a function or undefined: {Operations.Describe(compare)}"
            );
    }

    // Methods that give a new array.

    private static JsValue Concat(Realm realm, JsObject array, ReadOnlySpan<JsValue> arguments)
    {
        JsObject result = ArrayLike(realm, array, 0);
        long next = 0;
        ConcatItem(realm, result, array.AsValue(), ref next);
        foreach (JsValue argument in arguments)
            ConcatItem(realm, result, argument, ref next);
        SetLength(result, next);
        return result.AsValue();
    }

    private static void ConcatItem(Realm realm, JsObject result, JsValue item, ref long next)
    {
        if (item.ObjectOrNull is not { } array || !IProxy.IsArray(array))
        {
            DefineAt(result, next++, item);
            return;
        }
        long length = Operations.LengthOf(realm, array);
        for (long i = 0; i < length; i++)
        {
            if (TryElementAt(array, i, out JsValue value))
                DefineAt(result, next + i, value);
        }
        next += length;
    }

    private static JsValue Slice(Realm realm, JsObject array, ReadOnlySpan<JsValue> arguments)
    {
        long length = Operations.LengthOf(realm, array);
        long start = Position(realm, arguments, 0, length, 0);
        long end = Position(realm, arguments, 1, length, length);
        long count = Math.Max(end - start, 0);
        JsObject result = ArrayLike(realm, array, count, CapacityFor(array, count));
        for (long i = 0; i < count; i++)
        {
            if (TryElementAt(array, start + i, out JsValue value))
                DefineAt(result, i, value);
        }
        SetLength(result, count);
        return result.AsValue();
    }

    // The result of the methods that leave the array as it is: `count` elements, a hole read as undefined.
    private static JsArray CopyOf(Realm realm, JsObject array, long count)
    {
        if (count > uint.MaxValue)
            throw JsException.Range("Invalid array length");
        return new JsArray(realm.ArrayPrototype, CapacityFor(array, count));
    }

    private static JsValue ToReversed(Realm realm, JsObject array, ReadOnlySpan<JsValue> arguments)
    {
        long length = Operations.LengthOf(realm, array);
        JsArray result = CopyOf(realm, array, length);
        for (long i = length - 1; i >= 0; i--)
            result.Append(ElementAt(array, i));
        return result.AsValue();
    }

    private static JsValue ToSorted(Realm realm, JsObject array, ReadOnlySpan<JsValue> arguments)
    {
        JsFunction? compare = Comparison(arguments);
        long length = Operations.LengthOf(realm, array);
        JsArray result = CopyOf(realm, array, length);
        var sorter = new ArraySorter(realm, compare);
        for (long i = 0; i < length; i++)
            sorter.Add(ElementAt(array, i));
        foreach (JsValue value in sorter.Sorted())
            result.Append(value);
        return result.AsValue();
    }

    private static JsValue ToSpliced(Realm realm, JsObject array, ReadOnlySpan<JsValue> arguments)
    {
        (long length, long start, long removed) = SpliceRange(realm, array, arguments);
        ReadOnlySpan<JsValue> items = arguments.Length > 2 ? arguments[2..] : [];
        CheckLength(length - removed, items.Length);
        JsArray result = CopyOf(realm, array, length - removed + items.Length);
        for (long i = 0; i < start; i++)
            result.Append(ElementAt(array, i));
        foreach (JsValue item in items)
            result.Append(item);
        for (long i = start + removed; i < length; i++)
            result.Append(ElementAt(array, i));
        return result.AsValue();
    }

    private static JsValue With(Realm realm, JsObject array, ReadOnlySpan<JsValue> arguments)
    {
        long length = Operations.LengthOf(realm, array);
        double index = Operations.ToIntegerOrInfinity(Operations.ToNumber(realm, Argument(arguments, 0)));
        double position = index < 0 ? length + index : index;
        if (position < 0 || position >= length)
            throw JsException.Range($"Invalid index : {NumberFormatter.ToString(index)}");
        JsArray result = CopyOf(realm, array, length);
        for (long i = 0; i < length; i++)
            result.Append(i == position ? Argument(arguments, 1) : ElementAt(array, i));
        return result.AsValue();
    }

    // Text.

    private static JsValue Join(Realm realm, JsObject array, JsValue separator, bool locale = false)
    {
        long length = Operations.LengthOf(realm, array);
        string between = separator.IsUndefined ? "," : Operations.ToString(realm, separator);
        if (!realm._joining.Add(array))
            return "";
        try
        {
            if ((length - 1) * (double)between.Length > MaxStringLength)
                throw JsException.Range("Invalid string length");
            var text = new StringBuilder();
            for (long i = 0; i < length; i++)
            {
                if (i > 0)
                    AppendText(text, between);
                JsValue value = ElementAt(array, i);
                if (!value.IsNullish)
                    AppendText(text, Operations.ToStringValue(realm, locale ? Invoke(realm, value, "toLocaleString") : value));
            }
            Heap.Allocate(Heap.StringBytes(text.Length));
            return text.ToString();
        }
        finally
        {
            realm._joining.Remove(array);
        }
    }

    private static void AppendText(StringBuilder text, JsValue part)
    {
        if (text.Length + (long)part.StringLength > MaxStringLength)
            throw JsException.Range("Invalid string length");
        Heap.Allocate(2L * part.StringLength);
        text.Append(part.AsStringUnchecked);
    }
}
