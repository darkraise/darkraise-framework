using Darkraise.Scripting.Compiling;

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
        if (_index >= (array?.Length ?? (_target as JsTypedArray)?.Length ?? Operations.LengthOf(realm, _target)))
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
            value =
                _target is JsTypedArray typed ? typed.At(index)
                : _target is JsArguments arguments && arguments.TryGetWhole((uint)index, out JsValue passed) ? passed
                : _target.Get(new PropertyKey(NumberFormatter.ToString(index)));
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

    // The argument of yield*.
    Delegation,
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

    public JsObject Iterator => _iterator;

    // The generator behind it, which the interpreter resumes in its own loop.
    public JsGenerator? Generator => _builtIn as JsGenerator;

    public bool IsDone { get; set; }

    // Of a for await or an async yield* over a sync iterable: its values are awaited.
    public bool IsFromSync { get; private init; }

    private IteratorRecord(Realm realm, JsObject iterator, JsValue next)
        : base(Bytes)
    {
        _realm = realm;
        _iterator = iterator;
        _next = next;
        if (next.ObjectOrNull is NativeFunction { IsIteratorNext: true })
            _builtIn =
                iterator is JsGenerator { Frame.Function: { } function } && function.Realm != realm
                    ? null
                    : iterator as JsIterator;
    }

    // GetIterator; `text` is the iterable as the source shows it.
    public static IteratorRecord From(Realm realm, JsValue iterable, SourceQuote text, IterableUse use)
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

    // GetIterator with the hint async: a sync iterable's iterator is stepped with its values awaited.
    public static IteratorRecord FromAsync(Realm realm, JsValue iterable, SourceQuote text)
    {
        JsValue method = Operations.GetValue(realm, iterable, realm.SymbolAsyncIterator);
        if (!method.IsNullish)
        {
            if (method.ObjectOrNull is not JsFunction function)
                throw JsException.Type($"{Operations.DescribeTyped(method)} is not a function");
            if (function.Call(iterable, []).ObjectOrNull is not { } iterator)
                throw JsException.Type("Result of the Symbol.asyncIterator method is not an object");
            return new IteratorRecord(realm, iterator, iterator.Get("next"));
        }
        if (Operations.GetValue(realm, iterable, realm.SymbolIterator).ObjectOrNull is not JsFunction sync)
            throw JsException.Type($"{text.Text ?? Operations.Describe(iterable)} is not async iterable");
        if (sync.Call(iterable, []).ObjectOrNull is not { } source)
            throw JsException.Type("Result of the Symbol.iterator method is not an object");
        return new IteratorRecord(realm, source, source.Get("next")) { IsFromSync = true };
    }

    public static JsException NotIterable(JsValue value, SourceQuote text, IterableUse use)
    {
        bool isPrimitive = !value.IsObject && !value.IsNullish;
        if (use == IterableUse.Argument || (value.IsNullish && text.Text is null) || use == IterableUse.Delegation && isPrimitive)
        {
            return JsException.Type(
                $"{Operations.DescribeTyped(value)} is not iterable (cannot read property Symbol(Symbol.iterator))"
            );
        }
        if (use == IterableUse.Delegation)
            return JsException.Type("yield* (intermediate value) is not iterable");
        return use == IterableUse.Call
            ? JsException.Type("Spread syntax requires ...iterable[Symbol.iterator] to be a function")
            : JsException.Type($"{text.Text ?? Operations.Describe(value)} is not iterable");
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
        if (IsDone)
            return false;
        // Done until the step succeeds: a step that throws leaves nothing to close.
        IsDone = true;
        if (_builtIn is not null)
        {
            IsDone = !_builtIn.MoveNext(_realm, out value);
            return !IsDone;
        }
        if (_next.ObjectOrNull is not JsFunction next)
            throw JsException.Type($"{Operations.Describe(_next)} is not a function");
        JsObject result = ResultObject(next.Call(_iterator.AsValue(), []));
        if (Operations.ToBoolean(result.Get("done")))
            return false;
        value = result.Get("value");
        IsDone = false;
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
        if (IsDone)
            return null;
        IsDone = true;
        return MethodFor(ResumeMode.Return)?.Call(_iterator.AsValue(), []);
    }

    // The iterator's next, throw or return; null for one of the last two it has not.
    public JsFunction? MethodFor(ResumeMode mode)
    {
        JsValue method = mode switch
        {
            ResumeMode.Next => _next,
            ResumeMode.Throw => _iterator.Get("throw"),
            _ => _iterator.Get("return"),
        };
        if (mode != ResumeMode.Next && method.IsNullish)
            return null;
        return method.ObjectOrNull as JsFunction
            ?? throw JsException.Type($"{Operations.DescribeTyped(method)} is not a function");
    }

    // A built-in iterator's step without a result object; false when it has no built-in next.
    public bool TryStepBuiltIn(out bool done, out JsValue value)
    {
        value = default;
        done = false;
        if (_builtIn is null)
            return false;
        done = !_builtIn.MoveNext(_realm, out value);
        return true;
    }

    public static JsObject ResultObject(JsValue result) =>
        result.ObjectOrNull ?? throw JsException.Type($"Iterator result {Operations.Describe(result)} is not an object");

    internal override void Trace(HeapTracer tracer)
    {
        tracer.Add(Bytes);
        tracer.Visit(_iterator);
        tracer.Visit(_next);
    }
}
