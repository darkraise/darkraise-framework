namespace Darkraise.Scripting.Runtime;

/// <summary>A built-in iterator object. The interpreter steps it directly while its <c>next</c> is the built-in one.</summary>
internal abstract class JsIterator(JsObject prototype) : JsObject(prototype)
{
    // The next value, or false once there is none.
    public abstract bool MoveNext(Realm realm, out JsValue value);
}

/// <summary>What an iterator gives for each element.</summary>
internal enum IterationKind
{
    Values,
    Keys,
    Entries,
}

/// <summary>The iterator of an array or an array-like object: its length is read again at each step.</summary>
internal sealed class ArrayIterator(Realm realm, JsObject target, IterationKind kind) : JsIterator(realm.ArrayIteratorPrototype)
{
    private JsObject? _target = target;
    private long _index;

    public override bool MoveNext(Realm realm, out JsValue value)
    {
        value = default;
        if (_target is null)
            return false;
        var array = _target as JsArray;
        if (_index >= (array?.Length ?? Operations.LengthOf(realm, _target)))
        {
            _target = null;
            return false;
        }
        long index = _index++;
        if (kind == IterationKind.Keys)
        {
            value = index;
            return true;
        }
        if (array is null || !array.TryGetDense((uint)index, out value))
            value = _target.Get(new PropertyKey(NumberFormatter.ToString(index)));
        if (kind == IterationKind.Entries)
            value = new JsArray(realm.ArrayPrototype, [index, value]).AsValue();
        return true;
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(_target);
    }
}

/// <summary>The iterator of a string's code points; a lone surrogate comes as itself.</summary>
internal sealed class StringIterator(JsObject prototype, string text) : JsIterator(prototype)
{
    private int _index;

    public override bool MoveNext(Realm realm, out JsValue value)
    {
        value = default;
        if (_index >= text.Length)
            return false;
        int length = char.IsSurrogatePair(text, _index) ? 2 : 1;
        value = text.Substring(_index, length);
        _index += length;
        return true;
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.VisitReference(text);
    }
}

/// <summary>What the iterable stands in, for the message when it is not one.</summary>
internal enum IterableUse
{
    Loop,
    Pattern,
    Literal,
    Call,

    // The argument of a built-in.
    Argument,
}

/// <summary>
/// An iterator being stepped by a loop, a pattern or a spread. It is done once it said so or threw: a done one is not
/// closed.
/// </summary>
internal sealed class IteratorRecord : HeapItem
{
    private const int Bytes = 96;

    private readonly Realm _realm;
    private readonly JsObject _iterator;
    private readonly JsValue _next;
    private readonly JsIterator? _builtIn;
    private bool _done;

    private IteratorRecord(Realm realm, JsObject iterator, JsValue next)
        : base(Bytes)
    {
        _realm = realm;
        _iterator = iterator;
        _next = next;
        if (next.ObjectOrNull is NativeFunction { IsIteratorNext: true })
            _builtIn = iterator as JsIterator;
    }

    // GetIterator; `text` is the iterable as the source shows it, null for none.
    public static IteratorRecord From(Realm realm, JsValue iterable, string? text, IterableUse use)
    {
        if (iterable.IsNullish)
            throw NotIterable(iterable, text, use);
        JsValue method = Operations.GetValue(realm, iterable, realm.SymbolIterator);
        if (method.ObjectOrNull is not JsFunction function)
            throw NotIterable(iterable, text, use);
        return From(realm, iterable, function);
    }

    // The same with the Symbol.iterator method at hand.
    public static IteratorRecord From(Realm realm, JsValue iterable, JsFunction method)
    {
        if (method.Call(iterable, []).ObjectOrNull is not { } iterator)
            throw JsException.Type("Result of the Symbol.iterator method is not an object");
        return new IteratorRecord(realm, iterator, iterator.Get("next"));
    }

    public static JsException NotIterable(JsValue value, string? text, IterableUse use)
    {
        if (use == IterableUse.Argument || (value.IsNullish && text is null))
        {
            return JsException.Type(
                $"{Operations.DescribeTyped(value)} is not iterable (cannot read property Symbol(Symbol.iterator))"
            );
        }
        return use == IterableUse.Call
            ? JsException.Type("Spread syntax requires ...iterable[Symbol.iterator] to be a function")
            : JsException.Type($"{text ?? Operations.Describe(value)} is not iterable");
    }

    // Passes every value to a built-in's step; one that throws closes the iterator, as leaving a for...of loop does.
    public void ForEach(Action<JsValue> step)
    {
        JsException thrown;
        try
        {
            while (MoveNext(out JsValue value))
            {
                Heap.Step();
                step(value);
            }
            return;
        }
        catch (JsException exception)
        {
            thrown = exception;
        }
        // Not in the catch block, which would keep the native stack below it until it ends.
        CloseQuietly();
        throw thrown;
    }

    public bool MoveNext(out JsValue value)
    {
        value = default;
        if (_done)
            return false;
        // Done until the step succeeds: a step that throws leaves nothing to close.
        _done = true;
        if (_builtIn is not null)
        {
            _done = !_builtIn.MoveNext(_realm, out value);
            return !_done;
        }
        if (_next.ObjectOrNull is not JsFunction next)
            throw JsException.Type($"{Operations.Describe(_next)} is not a function");
        JsObject result = ResultObject(next.Call(_iterator.AsValue(), []));
        if (Operations.ToBoolean(result.Get("done")))
            return false;
        value = result.Get("value");
        _done = false;
        return true;
    }

    // Ends the iteration early: calls the iterator's return(), unless it is done.
    public void Close()
    {
        if (CallReturn() is { } result)
            ResultObject(result);
    }

    // The same as an exception leaves the loop: that exception goes on, whatever return() does.
    public void CloseQuietly()
    {
        try
        {
            CallReturn();
        }
        catch (JsException) { }
    }

    private JsValue? CallReturn()
    {
        if (_done)
            return null;
        _done = true;
        JsValue method = _iterator.Get("return");
        if (method.IsNullish)
            return null;
        return method.ObjectOrNull is JsFunction function
            ? function.Call(_iterator.AsValue(), [])
            : throw JsException.Type($"{Operations.Describe(method)} is not a function");
    }

    private static JsObject ResultObject(JsValue result) =>
        result.ObjectOrNull ?? throw JsException.Type($"Iterator result {Operations.Describe(result)} is not an object");

    internal override void Trace(HeapTracer tracer)
    {
        tracer.Add(Bytes);
        tracer.Visit(_iterator);
        tracer.Visit(_next);
    }
}
