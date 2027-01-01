using System.Runtime.InteropServices;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Scripting.Parsing;

internal enum ScopeKind
{
    Program,
    Function,

    // The body of a function whose parameters contain expressions, which see the parameters but not what the body
    // declares.
    FunctionBody,

    // A named function expression's own name.
    FunctionName,
    Block,
    Catch,
    Class,

    // A `with` statement's body: its object is asked for each name first.
    With,
}

internal enum BindingKind
{
    Var,

    // A function declaration: var-like at a function's or the program's top level, lexical in a block.
    Function,
    Parameter,
    Let,
    Const,
    Class,
    CatchParameter,

    // A named function expression's own name: read-only, and assigning to it is ignored outside strict code.
    FunctionName,

    // A named class's name inside its body: read-only.
    ClassName,

    // A function's implicit `arguments`.
    Arguments,

    // In a class's scope: a private name (#x), and what the class keeps for its initializers, under names no script can
    // write.
    PrivateName,
    ClassValue,

    // A module's name for a binding of another: read-only.
    Import,

    // An object whose properties are names: a `with` statement's, or the variables that direct evals made in a function,
    // which is undefined until there is one. No script can write its name.
    Object,
}

/// <summary>Where compiled code keeps a binding.</summary>
internal enum LocationKind : byte
{
    None,
    Register,
    Environment,
    Global,

    // Another module's binding, by its place among the module's imports.
    Import,
}

internal readonly record struct Location(LocationKind Kind, int Index, int Environment);

internal sealed class Binding(string name, BindingKind kind, Scope scope)
{
    public string Name { get; } = name;

    public BindingKind Kind { get; set; } = kind;

    public Scope Scope { get; } = scope;

    // Referenced from a function other than the one that declares it, so it outlives its frame.
    public bool Captured { get; set; }

    // Let, const and class bindings, a class's name inside it, and function declarations in a block: in their temporal
    // dead zone until declared.
    public bool IsLexical =>
        Kind is BindingKind.Let or BindingKind.Const or BindingKind.Class or BindingKind.ClassName
        || (Kind == BindingKind.Function && Scope.Kind is ScopeKind.Block or ScopeKind.Catch);

    // A parameter that another parameter's default may read before it has its value.
    public bool StartsUnbound { get; init; }

    // A block's function declaration that is neither async nor a generator.
    public bool IsPlainFunction { get; init; }

    // A variable that a function declared in a block makes in the function around it (Annex B.3.2).
    public bool IsFromBlock { get; init; }

    // Something assigns to it besides its declaration.
    public bool IsAssigned { get; set; }

    // A variable or function of an eval of sloppy code, which is no binding of the eval's own.
    public bool IsTaken { get; set; }

    // Of a binding outside of the text that an eval compiles: where it is kept.
    public EvalPlace? Place { get; init; }

    // Of an import: its place among the module's imports.
    public int ImportIndex { get; set; }

    // What the compiler notes. Where it is kept:
    public Location Location { get; set; }

    // Whether the declaration of a lexical one ran before the code being compiled: that is emitted in the order it runs, but
    // for a switch, which jumps over declarations, and a function declared further down, compiled where its scope starts.
    public bool IsDeclared { get; set; }

    // Whether some code may find it in its dead zone.
    public bool IsChecked { get; set; }

    public override string ToString() => $"{Kind} {Name}";
}

/// <summary>
/// A lexical environment of the program, a function, a block or a class, with the bindings declared in it. The parser
/// fills it as it reads declarations; <see cref="ScopeResolver"/> then binds each identifier to one of them.
/// </summary>
internal sealed class Scope(ScopeKind kind, Scope? parent, FunctionNode? function)
{
    private const int BindingBytes = 128;
    private const string ObjectName = "names of an object";

    // Most scopes have a few names, which are found as fast without an index.
    private const int MostUnindexed = 8;

    private Dictionary<string, Binding>? _index;

    // Names var-declared in this scope or in a scope inside it that hoist through it.
    private HashSet<string>? _varNames;

    public ScopeKind Kind { get; } = kind;

    // A switch's cases: one of them may run without the declarations of those before it.
    public bool IsSwitch { get; set; }

    // Set by the parser, then corrected by ScopeResolver from the tree: an arrow function's parameters are read
    // before the parser knows they are parameters.
    public Scope? Parent { get; set; } = parent;

    // The function whose frame holds this scope's bindings; null at the program's top level. Set from the tree by
    // ScopeResolver, as Parent is.
    public FunctionNode? Function { get; set; } = function;

    public List<Binding> Bindings { get; } = [];

    // The function declarations to create when the scope is entered, in source order.
    public ReadOnlySpan<FunctionNode> HoistedFunctions => CollectionsMarshal.AsSpan(_hoisted);

    private List<FunctionNode>? _hoisted;

    public void Hoist(FunctionNode function) => (_hoisted ??= []).Add(function);

    // The object whose names come after the scope's own: a `with` statement's, or what a function's direct evals declare.
    public Binding? Object { get; private set; }

    // A direct eval inside may read any of its names, so all of them outlive their frame.
    public bool IsFindable { get; private set; }

    // A catch scope whose parameter is a plain identifier, which a var of the same name may pass (Annex B).
    public bool SimpleCatchParameter { get; set; }

    // A class's scope while its heritage is resolved: its private names are not in reach there.
    public bool HidesPrivateNames { get; set; }

    public bool IsVarScope => Kind is ScopeKind.Program or ScopeKind.Function or ScopeKind.FunctionBody;

    // Whether the variables declared inside are its own: not for the text of an eval, whose variables are of the code around it.
    public bool HoldsVariables => IsVarScope && Function is not { EvalVariables: not null };

    public Binding? Find(string name)
    {
        if (_index is not null)
            return _index.GetValueOrDefault(name);
        foreach (Binding binding in Bindings)
            if (binding.Name == name)
                return binding;
        return null;
    }

    public bool HasVarName(string name) => _varNames?.Contains(name) == true;

    public Binding AddObject(EvalPlace? place = null) => Object ??= Add(ObjectName, BindingKind.Object, place: place);

    public void KeepFindable()
    {
        IsFindable = true;
        foreach (Binding binding in Bindings)
            binding.Captured = true;
    }

    // Takes out the variables and functions, which are of the code around an eval.
    public List<Binding> TakeVariables()
    {
        List<Binding> taken = Bindings.FindAll(static binding => binding.Kind is BindingKind.Var or BindingKind.Function);
        Bindings.RemoveAll(static binding => binding.Kind is BindingKind.Var or BindingKind.Function);
        foreach (Binding binding in taken)
        {
            binding.IsTaken = true;
            _index?.Remove(binding.Name);
        }
        return taken;
    }

    public void AddVarName(string name) => (_varNames ??= new HashSet<string>(StringComparer.Ordinal)).Add(name);

    public Binding Add(
        string name,
        BindingKind kind,
        bool startsUnbound = false,
        bool plainFunction = false,
        bool fromBlock = false,
        EvalPlace? place = null
    )
    {
        Heap.Allocate(BindingBytes);
        var binding = new Binding(name, kind, this)
        {
            StartsUnbound = startsUnbound,
            IsPlainFunction = plainFunction,
            IsFromBlock = fromBlock,
            Place = place,
            Captured = IsFindable,
        };
        Bindings.Add(binding);
        if (_index is not null)
            _index.Add(name, binding);
        else if (Bindings.Count > MostUnindexed)
            _index = Bindings.ToDictionary(static known => known.Name, StringComparer.Ordinal);
        return binding;
    }
}
