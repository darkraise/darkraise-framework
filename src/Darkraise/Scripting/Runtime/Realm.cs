using Darkraise.Scripting.Compiling;

namespace Darkraise.Scripting.Runtime;

/// <summary>
/// One global environment: the intrinsic objects, the global object, the global lexical bindings shared by every
/// script, the well-known symbols, and the interpreter that runs code in it.
/// </summary>
internal sealed partial class Realm
{
    // Strings longer than 2^26 code units are refused (D10).
    public const int MaxStringLength = 1 << 26;

    private readonly Dictionary<string, GlobalLexical> _lexicals = new(StringComparer.Ordinal);
    private readonly JsObject[] _errorPrototypes = new JsObject[Enum.GetValues<ErrorType>().Length];

    public Realm(
        ScriptLimits limits,
        Func<TimeSpan> clock,
        Action<ScriptConsoleLevel, string>? console,
        Func<JsException?>? codeFromText = null,
        Realm? sibling = null
    )
    {
        Limits = limits;
        Root = new RealmRoot(this);
        _registry = sibling?._registry ?? new(StringComparer.Ordinal);
        SymbolIterator = sibling?.SymbolIterator ?? new("Symbol.iterator");
        SymbolAsyncIterator = sibling?.SymbolAsyncIterator ?? new("Symbol.asyncIterator");
        SymbolUnscopables = sibling?.SymbolUnscopables ?? new("Symbol.unscopables");
        SymbolToPrimitive = sibling?.SymbolToPrimitive ?? new("Symbol.toPrimitive");
        SymbolHasInstance = sibling?.SymbolHasInstance ?? new("Symbol.hasInstance");
        SymbolToStringTag = sibling?.SymbolToStringTag ?? new("Symbol.toStringTag");
        SymbolSpecies = sibling?.SymbolSpecies ?? new("Symbol.species");
        CodeFromText = codeFromText;
        Clock = clock;
        Console = console;
        ObjectPrototype = new JsObject(null) { HasFixedPrototype = true };
        FunctionPrototype = new NativeFunction(this, ObjectPrototype);
        AsyncFunctionPrototype = new JsObject(FunctionPrototype);
        GeneratorFunctionPrototype = new JsObject(FunctionPrototype);
        AsyncGeneratorFunctionPrototype = new JsObject(FunctionPrototype);
        ArrayPrototype = new JsArray(ObjectPrototype);
        StringPrototype = new JsPrimitiveObject(ObjectPrototype, "");
        NumberPrototype = new JsPrimitiveObject(ObjectPrototype, 0);
        BooleanPrototype = new JsPrimitiveObject(ObjectPrototype, false);
        SymbolPrototype = new JsObject(ObjectPrototype);
        BigIntPrototype = new JsObject(ObjectPrototype);
        IteratorPrototype = new JsObject(ObjectPrototype);
        ArrayIteratorPrototype = new JsObject(IteratorPrototype);
        StringIteratorPrototype = new JsObject(IteratorPrototype);
        GeneratorPrototype = new JsObject(IteratorPrototype);
        AsyncIteratorPrototype = new JsObject(ObjectPrototype);
        AsyncGeneratorPrototype = new JsObject(AsyncIteratorPrototype);
        GlobalObject = new JsObject(ObjectPrototype);
        GlobalThis = GlobalObject;
        Agent = sibling?.Agent ?? new Agent(this);
        Interpreter = new Interpreter(this);
        Agent.Join(this);
        AddIntrinsics();
    }

    public ScriptLimits Limits { get; }

    public Func<TimeSpan> Clock { get; }

    public Action<ScriptConsoleLevel, string>? Console { get; }

    public Interpreter Interpreter { get; }

    public Agent Agent { get; }

    public Heap Heap => Agent.Heap;

    public RealmRoot Root { get; }

    public JsObject ObjectPrototype { get; }

    public JsObject FunctionPrototype { get; }

    public JsObject AsyncFunctionPrototype { get; }

    public JsObject ArrayPrototype { get; }

    public JsObject StringPrototype { get; }

    public JsObject NumberPrototype { get; }

    public JsObject BooleanPrototype { get; }

    public JsObject SymbolPrototype { get; }

    public JsObject BigIntPrototype { get; }

    public JsObject GlobalObject { get; }

    // What scripts have as the global object: the object itself, or what stands for it in a window that can show other pages.
    public JsObject GlobalThis { get; private set; }

    public void StandFor(JsObject global)
    {
        GlobalThis = global;
        GlobalObject.DefineOwnProperty("globalThis", PropertyDescriptor.Data(global.AsValue(), PropertyFlags.Hidden));
    }

    // What the program the engine runs in keeps here (a page's bindings), and how the heap walk reaches the script
    // objects it holds (a document's wrappers, its timers).
    public object? Host { get; set; }

    public Action<HeapTracer>? TraceHost { get; set; }

    public JsSymbol SymbolIterator { get; }

    public JsSymbol SymbolAsyncIterator { get; }
    public JsSymbol SymbolUnscopables { get; }

    public JsSymbol SymbolToPrimitive { get; }

    public JsSymbol SymbolHasInstance { get; }

    public JsSymbol SymbolToStringTag { get; }

    public JsSymbol SymbolSpecies { get; }

    public JsObject ErrorPrototype(ErrorType type) => _errorPrototypes[(int)type];

    // Visits everything the realm's scripts can reach: the globals, the intrinsics and the running frames.
    public void Trace(HeapTracer tracer)
    {
        tracer.Visit(GlobalObject);
        tracer.Visit(GlobalThis);
        foreach (GlobalLexical lexical in _lexicals.Values)
            tracer.Visit(lexical.Value);
        tracer.Visit(ObjectPrototype);
        tracer.Visit(FunctionPrototype);
        tracer.Visit(AsyncFunctionPrototype);
        tracer.Visit(ArrayPrototype);
        tracer.Visit(StringPrototype);
        tracer.Visit(NumberPrototype);
        tracer.Visit(BooleanPrototype);
        tracer.Visit(SymbolPrototype);
        tracer.Visit(BigIntPrototype);
        tracer.Visit(IteratorPrototype);
        tracer.Visit(ArrayIteratorPrototype);
        tracer.Visit(StringIteratorPrototype);
        TraceGenerators(tracer);
        foreach (JsObject prototype in _errorPrototypes)
            tracer.Visit(prototype);
        // Built-ins the realm hands out itself, which a script may have deleted from where it finds them.
        tracer.Visit(_objectConstructor);
        tracer.Visit(_arrayConstructor);
        tracer.Visit(FunctionHasInstance);
        tracer.Visit(Eval);
        tracer.Visit(ArrayValues);
        tracer.Visit(_stackGetter);
        tracer.Visit(_stackSetter);
        TraceRegistry(tracer);
        TraceCollections(tracer);
        TracePromises(tracer);
        Modules?.Trace(tracer);
        TraceRegExps(tracer);
        tracer.Visit(_datePrototype);
        TraceIntl(tracer);
        TraceHost?.Invoke(tracer);
        Interpreter.Trace(tracer);
    }

    // Errors.

    public JsError CreateError(ErrorType type, string message, SourcePosition position)
    {
        var error = new JsError(ErrorPrototype(type)) { Position = position };
        AddStackTo(error);
        error.Add("message", message, PropertyFlags.Hidden);
        return error;
    }

    // Makes the error object of a pending exception, placed where the interpreter is.
    public JsValue Materialize(JsException exception)
    {
        if (exception.IsPending)
        {
            if (!exception.Position.IsKnown)
                exception.Position = Interpreter.CurrentPosition;
            exception.Materialize(CreateError(exception.PendingType, exception.Message, exception.Position).AsValue());
        }
        return exception.Value;
    }

    // Global bindings.

    // GlobalDeclarationInstantiation: refuses a name declared twice across scripts, then makes the bindings. A refusal
    // is placed at the script's start, since no code of it runs.
    public void DeclareGlobals(ProgramCode program, SourcePosition at)
    {
        foreach ((string name, _) in program.LexicalNames)
        {
            if (_lexicals.ContainsKey(name))
                throw Redeclared(name, at);
            if (GlobalObject.TryGetOwnProperty(name, out PropertyDescriptor existing) && !existing.Configurable)
                throw Redeclared(name, at);
        }
        foreach (string name in program.VarNames.Concat(program.Functions.Select(f => f.Name)))
        {
            if (_lexicals.ContainsKey(name))
                throw Redeclared(name, at);
        }
        foreach ((string name, bool isConst) in program.LexicalNames)
            _lexicals[name] = new GlobalLexical(isConst);
        foreach ((string name, FunctionTemplate template) in program.Functions)
        {
            DeclareGlobalFunction(name, new ScriptFunction(this, template, null).AsValue(), isDeletable: false);
        }
        foreach (string name in program.VarNames.Concat(program.BlockNames.Where(name => !_lexicals.ContainsKey(name))))
        {
            if (!GlobalObject.HasOwnProperty(name))
            {
                GlobalObject.DefineOwnProperty(
                    name,
                    PropertyDescriptor.Data(JsValue.Undefined, PropertyFlags.Writable | PropertyFlags.Enumerable)
                );
            }
        }
    }

    private static JsException Redeclared(string name, SourcePosition at)
    {
        JsException exception = JsException.Syntax($"Identifier '{name}' has already been declared");
        exception.Position = at;
        return exception;
    }

    // The members of Element's @@unscopables: a handler attribute's `remove` is not its element's method.
    private static readonly HashSet<string> Unscopable = new(StringComparer.Ordinal)
    {
        "after",
        "append",
        "before",
        "prepend",
        "remove",
        "replaceChildren",
        "replaceWith",
        "slot",
    };

    // The object of a handler attribute's scope that has a name, or null for a global's.
    public static JsObject? ScopeOf(JsObject[]? scope, string name)
    {
        if (scope is null || Unscopable.Contains(name))
            return null;
        foreach (JsObject obj in scope)
            if (obj.HasProperty(name))
                return obj;
        return null;
    }

    // Only grows, so a name that was not among them is looked for again when it changed.
    public int LexicalCount => _lexicals.Count;

    public GlobalLexical? FindLexical(string name) => _lexicals.GetValueOrDefault(name);

    public JsValue GetGlobal(string name, JsObject[]? scope = null)
    {
        if (ScopeOf(scope, name) is { } holder)
            return holder.Get(name);
        if (_lexicals.TryGetValue(name, out GlobalLexical? lexical))
            return lexical.Value.IsEmpty ? throw DeadZone(name) : lexical.Value;
        if (GlobalObject.TryGetOwnProperty(name, out PropertyDescriptor own) && !own.IsAccessor)
            return own.Value;
        if (!GlobalObject.HasProperty(name))
            throw JsException.Reference($"{name} is not defined");
        return GlobalObject.Get(name);
    }

    public string TypeofGlobal(string name, JsObject[]? scope = null)
    {
        if (ScopeOf(scope, name) is { } holder)
            return Operations.TypeOf(holder.Get(name));
        if (_lexicals.TryGetValue(name, out GlobalLexical? lexical))
            return lexical.Value.IsEmpty ? throw DeadZone(name) : Operations.TypeOf(lexical.Value);
        return GlobalObject.HasProperty(name) ? Operations.TypeOf(GlobalObject.Get(name)) : "undefined";
    }

    public void SetGlobal(string name, JsValue value, bool strict, JsObject[]? scope = null)
    {
        if (ScopeOf(scope, name) is { } holder)
        {
            if (!holder.Set(name, value, holder.AsValue()) && strict)
                throw JsException.Type($"Cannot assign to read only property '{name}' of object '#<{holder.Class}>'");
            return;
        }
        if (_lexicals.TryGetValue(name, out GlobalLexical? lexical))
        {
            if (lexical.Value.IsEmpty)
                throw DeadZone(name);
            if (lexical.IsConst)
                throw JsException.Type("Assignment to constant variable.");
            lexical.Value = value;
            return;
        }
        if (strict && !GlobalObject.HasProperty(name))
            throw JsException.Reference($"{name} is not defined");
        if (!GlobalObject.Set(name, value, GlobalThis.AsValue()) && strict)
            throw JsException.Type($"Cannot assign to read only property '{name}' of object '#<Object>'");
    }

    public void SetGlobalVar(string name, JsValue value)
    {
        if (!_lexicals.ContainsKey(name))
            GlobalObject.Set(name, value, GlobalThis.AsValue());
    }

    public void InitializeGlobalLexical(string name, JsValue value) => _lexicals[name].Value = value;

    public bool DeleteGlobal(string name) => !_lexicals.ContainsKey(name) && GlobalObject.Delete(name);

    public static JsException DeadZone(string name) => JsException.Reference($"Cannot access '{name}' before initialization");

    // Helpers for built-ins.

    public NativeFunction Method(JsObject target, string name, int length, NativeCall call) =>
        Method(target, name, name, length, call);

    public NativeFunction Method(JsObject target, in PropertyKey key, string name, int length, NativeCall call)
    {
        var function = new NativeFunction(this, name, length, call);
        target.Add(key, function.AsValue(), PropertyFlags.Hidden);
        return function;
    }

    public void Accessor(JsObject target, in PropertyKey key, string name, NativeCall getter, NativeCall? setter = null) =>
        target.AddAccessor(
            key,
            new NativeFunction(this, $"get {name}", 0, getter),
            setter is null ? null : new NativeFunction(this, $"set {name}", 1, setter),
            PropertyFlags.Configurable
        );

    // What a built-in constructor's object inherits from: the prototype of new.target, so a class can extend it.
    public static JsObject PrototypeFor(JsObject? newTarget, JsObject fallback)
    {
        if (newTarget?.GetAt(ScriptFunction.PrototypeIndex, "prototype").ObjectOrNull is { } prototype)
            return prototype;
        // Its realm is asked for, which a revoked proxy has none of.
        (newTarget as IProxy)?.Traps.Target("construct");
        return fallback;
    }
}

/// <summary>A global <c>let</c>, <c>const</c> or class: it is never removed.</summary>
internal sealed class GlobalLexical(bool isConst)
{
    public JsValue Value = JsValue.Empty;
    public readonly bool IsConst = isConst;
}
