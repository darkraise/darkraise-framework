using Darkraise.Scripting.Compiling;

namespace Darkraise.Scripting.Runtime;

/// <summary>A callable object of a realm.</summary>
internal abstract class JsFunction(Realm realm, JsObject? prototype) : JsObject(prototype)
{
    public Realm Realm { get; } = realm;

    public override string Class => "Function";

    public override bool IsCallable => true;

    public abstract bool IsConstructor { get; }

    public abstract JsValue Call(JsValue thisValue, ReadOnlySpan<JsValue> arguments);

    public abstract JsValue Construct(ReadOnlySpan<JsValue> arguments, JsObject newTarget);

    // The length and name properties every function has, in V8's order.
    protected void AddLengthAndName(int length, string name)
    {
        Add("length", length, PropertyFlags.Configurable);
        Add("name", name, PropertyFlags.Configurable);
    }
}

/// <summary>A function made from script: compiled code and the environment it closes over.</summary>
internal sealed class ScriptFunction : JsFunction
{
    public ScriptFunction(Realm realm, FunctionTemplate template, Environment? environment)
        : base(realm, realm.FunctionPrototype)
    {
        Template = template;
        Environment = environment;
        AddLengthAndName(template.Length, template.Name);
        if (template.IsConstructor)
        {
            var prototype = new JsObject(realm.ObjectPrototype);
            prototype.Add("constructor", AsValue(), PropertyFlags.Hidden);
            Add("prototype", prototype.AsValue(), PropertyFlags.Writable);
        }
    }

    public FunctionTemplate Template { get; }

    public Environment? Environment { get; }

    public override bool IsConstructor => Template.IsConstructor;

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

    public NativeFunction(Realm realm, string name, int length, NativeCall call, NativeConstruct? construct = null)
        : base(realm, realm.FunctionPrototype)
    {
        _call = call;
        _construct = construct;
        AddLengthAndName(length, name);
    }

    // The realm's %Function.prototype%, made before the realm has one: itself a function returning undefined.
    internal NativeFunction(Realm realm, JsObject objectPrototype)
        : base(realm, objectPrototype) => _call = static (_, _, _) => JsValue.Undefined;

    public override bool IsConstructor => _construct is not null;

    public override JsValue Call(JsValue thisValue, ReadOnlySpan<JsValue> arguments) =>
        Realm.Interpreter.CallNative(_call, thisValue, arguments);

    public override JsValue Construct(ReadOnlySpan<JsValue> arguments, JsObject newTarget) =>
        _construct is null
            ? throw JsException.Type($"{Get("name")} is not a constructor")
            : Realm.Interpreter.ConstructNative(_construct, arguments, newTarget);
}

/// <summary>The bindings of a scope that inner functions capture, kept past the frame that made them.</summary>
internal sealed class Environment(JsValue[] slots, Environment? parent)
{
    public JsValue[] Slots { get; } = slots;

    public Environment? Parent { get; } = parent;
}
