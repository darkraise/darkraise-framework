using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

// AbortController and AbortSignal (DOM §3).
internal sealed partial class DomBindings
{
    private JsObject _signalPrototype = null!;

    private void AddAbort()
    {
        JsObject signals = _signalPrototype = new JsObject(EventTargetPrototype);
        NativeFunction signal = Interface(
            "AbortSignal",
            signals,
            (JsObject)EventTargetPrototype.Get("constructor").ObjectOrNull!,
            null
        );
        Getter(signals, "aborted", static (_, self, _) => SignalThis(self).IsAborted);
        Getter(signals, "reason", static (_, self, _) => SignalThis(self).Reason);
        AddHandler(signals, "abort");
        Method(
            signals,
            "throwIfAborted",
            0,
            static (_, self, _) =>
                SignalThis(self) is { IsAborted: true } aborted ? throw new JsException(aborted.Reason) : JsValue.Undefined
        );
        Method(
            signal,
            "abort",
            0,
            static (realm, _, arguments) =>
            {
                DomBindings dom = Of(realm);
                var made = new DomAbortSignal(dom._signalPrototype);
                made.Abort(dom.AbortReason(arguments));
                return made.AsValue();
            }
        );
        Method(signal, "timeout", 1, static (realm, _, arguments) => Of(realm).TimeoutSignal(arguments));
        Method(signal, "any", 1, static (realm, _, arguments) => Of(realm).AnySignal(arguments));

        var controllers = new JsObject(Realm.ObjectPrototype);
        Interface(
            "AbortController",
            controllers,
            null,
            (realm, _, newTarget) =>
                new DomAbortController(Realm.PrototypeFor(newTarget, controllers), new DomAbortSignal(_signalPrototype)).AsValue()
        );
        Getter(controllers, "signal", static (_, self, _) => ControllerThis(self).Signal.AsValue());
        Method(
            controllers,
            "abort",
            0,
            static (realm, self, arguments) =>
            {
                DomAbortSignal aborted = ControllerThis(self).Signal;
                if (!aborted.IsAborted)
                    Of(realm).Abort(aborted, Of(realm).AbortReason(arguments));
                return JsValue.Undefined;
            }
        );
    }

    private static DomAbortSignal SignalThis(JsValue self) =>
        self.ObjectOrNull as DomAbortSignal ?? throw JsException.Type("Illegal invocation");

    private static DomAbortController ControllerThis(JsValue self) =>
        self.ObjectOrNull as DomAbortController ?? throw JsException.Type("Illegal invocation");

    private JsValue AbortReason(ReadOnlySpan<JsValue> arguments) =>
        Argument(arguments, 0) is { IsUndefined: false } given
            ? given
            : Realm.NewDomException(Realm.DomExceptionPrototype, "AbortError", "signal is aborted without reason");

    // The signal and those made from it are aborted before any listener of theirs runs.
    internal void Abort(DomAbortSignal signal, JsValue reason)
    {
        if (signal.IsAborted)
            return;
        signal.Abort(reason);
        var aborted = new List<DomAbortSignal> { signal };
        foreach (DomAbortSignal dependent in signal.Dependents)
        {
            Heap.Step();
            if (dependent.IsAborted)
                continue;
            dependent.Abort(reason);
            aborted.Add(dependent);
        }
        signal.Dependents.Clear();
        foreach (DomAbortSignal one in aborted)
        {
            one.RunSteps();
            one.RemoveListeners();
            Dispatch(Make(EventInterface.Event, "abort", bubbles: false, cancelable: false), null, one);
        }
    }

    private JsValue TimeoutSignal(ReadOnlySpan<JsValue> arguments)
    {
        RequireArguments(arguments, 1, "timeout", "AbortSignal");
        double milliseconds = Operations.ToNumber(Realm, arguments[0]);
        if (!double.IsFinite(milliseconds))
            throw JsException.Type(
                $"Failed to execute 'timeout' on 'AbortSignal': Value is {(double.IsNaN(milliseconds) ? "" : "infinite and ")}not of type 'unsigned long long'."
            );
        milliseconds = Math.Truncate(milliseconds);
        if (milliseconds is < 0 or > 9007199254740991)
            throw JsException.Type(
                "Failed to execute 'timeout' on 'AbortSignal': Value is outside the 'unsigned long long' value range."
            );
        var signal = new DomAbortSignal(_signalPrototype);
        var end = new NativeFunction(
            Realm,
            "",
            0,
            (realm, _, _) =>
            {
                Abort(signal, realm.NewDomException(realm.DomExceptionPrototype, "TimeoutError", "signal timed out"));
                return JsValue.Undefined;
            }
        );
        // What the timer's function holds is not seen by the heap walk.
        SetTimer(Realm, [end.AsValue(), Math.Min(milliseconds, int.MaxValue), signal.AsValue()], repeat: false);
        return signal.AsValue();
    }

    // A signal that is aborted with the first of others.
    private JsValue AnySignal(ReadOnlySpan<JsValue> arguments)
    {
        RequireArguments(arguments, 1, "any", "AbortSignal");
        if (arguments[0].ObjectOrNull is not { } list || list.Get(Realm.SymbolIterator).ObjectOrNull is not JsFunction iterate)
            throw JsException.Type(
                arguments[0].ObjectOrNull is null
                    ? "Failed to execute 'any' on 'AbortSignal': The provided value cannot be converted to a sequence."
                    : "Failed to execute 'any' on 'AbortSignal': The object must have a callable @@iterator property."
            );
        var sources = new List<DomAbortSignal>();
        IteratorRecord
            .From(Realm, arguments[0], iterate)
            .ForEach(value =>
            {
                Heap.Allocate(IntPtr.Size);
                sources.Add(
                    value.ObjectOrNull as DomAbortSignal
                        ?? throw JsException.Type(
                            "Failed to execute 'any' on 'AbortSignal': Failed to convert value to 'AbortSignal'."
                        )
                );
            });
        return Following(sources).AsValue();
    }

    private DomAbortSignal Following(List<DomAbortSignal> sources)
    {
        var any = new DomAbortSignal(_signalPrototype) { Sources = [] };
        if (sources.Find(source => source.IsAborted) is { } aborted)
        {
            any.Abort(aborted.Reason);
            return any;
        }
        // It follows the sources of a signal that is itself made from others, so that one abort reaches all at once.
        foreach (DomAbortSignal source in sources.SelectMany(source => source.Sources ?? [source]).Distinct())
        {
            Heap.Step();
            Heap.Allocate(2 * IntPtr.Size);
            any.Sources.Add(source);
            source.Dependents.Add(any);
        }
        return any;
    }
}

/// <summary>A signal as a script sees it, with the listeners it takes away and the signals that follow it.</summary>
internal sealed class DomAbortSignal(JsObject prototype) : ListenerTarget(prototype)
{
    private List<(EventListeners Of, EventListener Listener)> _removed = [];

    // What the page itself does when it is aborted (its abort algorithms), in order.
    private readonly LinkedList<(Action Run, HeapItem Held)> _steps = new();

    public bool IsAborted { get; private set; }

    public JsValue Reason { get; private set; }

    public List<DomAbortSignal> Dependents { get; } = [];

    // The signals one made by any() follows; null for any other.
    public List<DomAbortSignal>? Sources { get; init; }

    public void Abort(JsValue reason) => (IsAborted, Reason) = (true, reason);

    /// <summary>Takes a step when it is aborted, before its listeners hear of it, unless <see cref="Leave"/> comes first.</summary>
    public LinkedListNode<(Action Run, HeapItem Held)> Follow(Action step, HeapItem held)
    {
        Heap.Allocate(Heap.ObjectBytes);
        return _steps.AddLast((step, held));
    }

    public void Leave(LinkedListNode<(Action Run, HeapItem Held)> step)
    {
        if (step.List == _steps)
            _steps.Remove(step);
    }

    public void RunSteps()
    {
        while (_steps.First is { } step)
        {
            _steps.Remove(step);
            step.Value.Run();
        }
    }

    public void Removes(EventListeners listeners, EventListener listener)
    {
        Heap.Allocate(2 * IntPtr.Size);
        _removed.Add((listeners, listener));
        // Those gone by themselves are let go now and then.
        if (_removed.Count % 64 == 0)
        {
            Heap.Step(_removed.Count);
            _removed.RemoveAll(entry => entry.Listener.IsRemoved);
        }
    }

    public void RemoveListeners()
    {
        List<(EventListeners Of, EventListener Listener)> removed = _removed;
        _removed = [];
        foreach ((EventListeners listeners, EventListener listener) in removed)
        {
            Heap.Step();
            if (!listener.IsRemoved)
                listeners.Remove(listener);
        }
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(Reason);
        tracer.Add((long)_steps.Count * Heap.ObjectBytes);
        foreach ((_, HeapItem held) in _steps)
            tracer.Visit(held);
        // What the listeners are on may be held by nothing else, and one that is gone keeps its callback until it is let go.
        foreach ((EventListeners listeners, EventListener listener) in _removed)
        {
            tracer.Add(2 * IntPtr.Size);
            listeners.Trace(tracer);
            tracer.Visit(listener.Callback);
        }
        foreach (DomAbortSignal signal in Dependents.Concat(Sources ?? []))
        {
            tracer.Add(IntPtr.Size);
            tracer.Visit(signal);
        }
    }
}

internal sealed class DomAbortController(JsObject prototype, DomAbortSignal signal) : JsObject(prototype)
{
    public DomAbortSignal Signal { get; } = signal;

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(Signal);
    }
}
