using Darkraise.Scripting.Compiling;

namespace Darkraise.Scripting.Runtime;

/// <summary>A callable object of a realm.</summary>
internal abstract class JsFunction(Realm realm, JsObject? prototype) : JsObject(prototype)
{
    public Realm Realm { get; } = realm;

    public override string Class => "Function";

    public override bool IsCallable => true;

    public abstract bool IsConstructor { get; }

    // A function that only passes its call on to another: Function.prototype.call and apply, and bound functions.
    public virtual bool IsForwarder => false;

    public abstract JsValue Call(JsValue thisValue, ReadOnlySpan<JsValue> arguments);

    public abstract JsValue Construct(ReadOnlySpan<JsValue> arguments, JsObject newTarget);

    // Call of an accessor or a conversion, for code that may have the values to itself: an arrow function does not keep
    // the object it is called on, nor one without a parameter its argument.
    public JsValue CallHeld(JsValue thisValue, ReadOnlySpan<JsValue> arguments)
    {
        Interpreter interpreter = Realm.Interpreter;
        int held = interpreter.HeldCount;
        interpreter.Hold(thisValue);
        foreach (ref readonly JsValue argument in arguments)
            interpreter.Hold(argument);
        try
        {
            return Call(thisValue, arguments);
        }
        finally
        {
            interpreter.ReleaseTo(held);
        }
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(Realm.Root);
    }

    // The length and name properties every function has, in V8's order.
    protected void AddLengthAndName(double length, JsValue name)
    {
        Add("length", length, PropertyFlags.Configurable);
        Add("name", name, PropertyFlags.Configurable);
    }

    private protected static PropertyMap LengthAndName(double length, string name)
    {
        var map = new PropertyMap();
        map.Add("length", length, null, null, PropertyFlags.Configurable);
        map.Add("name", name, null, null, PropertyFlags.Configurable);
        return map;
    }
}

/// <summary>A function made from script: compiled code and the environment it closes over.</summary>
internal sealed class ScriptFunction : JsFunction
{
    // Where MakeOwn puts it, after the length and the name.
    public const int PrototypeIndex = 2;

    public ScriptFunction(Realm realm, FunctionTemplate template, Environment? environment)
        : base(realm, realm.FunctionPrototypeFor(template))
    {
        Template = template;
        Environment = environment;
        MakesOwn = true;
    }

    protected override PropertyMap MakeOwn()
    {
        PropertyMap map = LengthAndName(Template.Length, Template.Name);
        // A class's prototype is made with the class.
        if (Template.IsConstructor && !Template.IsClassConstructor)
        {
            var prototype = new JsObject(Realm.ObjectPrototype);
            prototype.Add("constructor", AsValue(), PropertyFlags.Hidden);
            map.Add("prototype", prototype.AsValue(), null, null, PropertyFlags.Writable);
        }
        if (Template.IsGenerator)
        {
            var prototype = new JsObject(Template.IsAsync ? Realm.AsyncGeneratorPrototype : Realm.GeneratorPrototype);
            map.Add("prototype", prototype.AsValue(), null, null, PropertyFlags.Writable);
        }
        return map;
    }

    public FunctionTemplate Template { get; }

    public Environment? Environment { get; }

    // The object a method was defined on, where `super.x` starts looking; an arrow function has its outer function's.
    public JsObject? HomeObject { get; set; }

    public override bool IsConstructor => Template.IsConstructor;

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(Environment);
        tracer.Visit(HomeObject);
        tracer.Visit(Template.Source.TemplateTexts);
        tracer.Visit(Template.Source.Imports);
        tracer.Visit(Template.Source.Kept);
        foreach (JsObject scope in Template.Source.Scope ?? [])
            tracer.Visit(scope);
    }

    public override JsValue Call(JsValue thisValue, ReadOnlySpan<JsValue> arguments) =>
        Realm.Interpreter.Call(this, thisValue, arguments);

    public override JsValue Construct(ReadOnlySpan<JsValue> arguments, JsObject newTarget) =>
        Realm.Interpreter.Construct(this, arguments, newTarget);
}

internal delegate JsValue NativeCall(Realm realm, JsValue thisValue, ReadOnlySpan<JsValue> arguments);

internal delegate JsValue NativeConstruct(Realm realm, ReadOnlySpan<JsValue> arguments, JsObject newTarget);

/// <summary>A built-in function implemented in C#.</summary>
internal sealed class NativeFunction : JsFunction
{
    private readonly NativeCall _call;
    private readonly NativeConstruct? _construct;
    private readonly int _length;

    public NativeFunction(Realm realm, string name, int length, NativeCall call, NativeConstruct? construct = null)
        : base(realm, realm.FunctionPrototype)
    {
        _call = call;
        _construct = construct;
        Name = name;
        _length = length;
        MakesOwn = true;
    }

    protected override PropertyMap MakeOwn() => LengthAndName(_length, Name);

    // The realm's %Function.prototype%, made before the realm has one: itself a function returning undefined.
    internal NativeFunction(Realm realm, JsObject objectPrototype)
        : base(realm, objectPrototype) => _call = static (_, _, _) => JsValue.Undefined;

    // Its own name, whatever a script makes of the `name` property.
    public string Name { get; } = "";

    public override bool IsConstructor => _construct is not null;

    public override bool IsForwarder => Forwarding != Forwarding.None;

    public Forwarding Forwarding { get; init; }

    // The built-in iterators' next(), which the interpreter may skip and step the iterator itself.
    public bool IsIteratorNext { get; init; }

    // The generators' next, throw and return, whose frame the interpreter pushes itself.
    public ResumeMode? Resumes { get; init; }

    public ResumeMode? ResumesAsync { get; init; }

    public bool IsResumption => Resumes is not null || ResumesAsync is not null;

    // What a call runs, for a function that neither passes the call on nor resumes a generator.
    public NativeCall? Direct => IsForwarder || IsResumption ? null : _call;

    public override JsValue Call(JsValue thisValue, ReadOnlySpan<JsValue> arguments) =>
        Realm.Interpreter.CallNative(_call, thisValue, arguments);

    public override JsValue Construct(ReadOnlySpan<JsValue> arguments, JsObject newTarget) =>
        _construct is null
            ? throw JsException.Type($"{Name} is not a constructor")
            : Realm.Interpreter.ConstructNative(_construct, arguments, newTarget);
}

/// <summary>How a built-in passes a call on to the function it is called on.</summary>
internal enum Forwarding
{
    None,

    // Function.prototype.call: the first argument is `this`, the others are the arguments.
    Call,

    // Function.prototype.apply: the second argument lists the arguments.
    Apply,
}

/// <summary>
/// A function made by <c>bind</c>. Binding a bound function binds the function it runs, with the arguments of both, so
/// a chain of them is never followed.
/// </summary>
internal sealed class BoundFunction : JsFunction
{
    private readonly JsValue _this;
    private readonly JsValue[] _arguments;

    public BoundFunction(JsFunction target, JsValue thisValue, ReadOnlySpan<JsValue> arguments, double length, JsValue name)
        : base(target.Realm, target.PrototypeNow())
    {
        var bound = target as BoundFunction;
        Target = bound?.Target ?? target;
        _this = bound?._this ?? thisValue;
        _arguments = Join(bound?._arguments, arguments);
        AddLengthAndName(length, name);
    }

    public JsFunction Target { get; }

    public override bool IsConstructor => Target.IsConstructor;

    public override bool IsForwarder => true;

    // Turns a call of this function into one of its target.
    public JsFunction Forward(ref JsValue thisValue, ref ReadOnlySpan<JsValue> arguments)
    {
        thisValue = _this;
        return Forward(ref arguments);
    }

    public JsFunction Forward(ref ReadOnlySpan<JsValue> arguments)
    {
        if (_arguments.Length > 0)
            arguments = arguments.Length == 0 ? _arguments : Join(_arguments, arguments);
        return Target;
    }

    public override JsValue Call(JsValue thisValue, ReadOnlySpan<JsValue> arguments) =>
        Realm.Interpreter.CallForwarded(this, thisValue, arguments);

    public override JsValue Construct(ReadOnlySpan<JsValue> arguments, JsObject newTarget)
    {
        JsFunction target = Forward(ref arguments);
        return target.Construct(arguments, ReferenceEquals(newTarget, this) ? target : newTarget);
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Add((long)_arguments.Length * Heap.ValueBytes);
        tracer.Visit(Target);
        tracer.Visit(_this);
        foreach (ref readonly JsValue argument in _arguments.AsSpan())
            tracer.Visit(argument);
    }

    private static JsValue[] Join(ReadOnlySpan<JsValue> first, ReadOnlySpan<JsValue> second)
    {
        if (first.Length + second.Length == 0)
            return [];
        Heap.Allocate((first.Length + (long)second.Length) * Heap.ValueBytes);
        return [.. first, .. second];
    }
}

/// <summary>The bindings of a scope that inner functions capture, kept past the frame that made them.</summary>
internal sealed class Environment(JsValue[] slots, Environment? parent) : HeapItem(Bytes + (long)slots.Length * Heap.ValueBytes)
{
    private const int Bytes = 40 + Heap.HeaderBytes;

    public JsValue[] Slots { get; } = slots;

    public Environment? Parent { get; } = parent;

    internal override void Trace(HeapTracer tracer)
    {
        tracer.Add(Bytes + (long)Slots.Length * Heap.ValueBytes);
        tracer.Visit(Parent);
        foreach (ref readonly JsValue slot in Slots.AsSpan())
            tracer.Visit(slot);
    }
}
