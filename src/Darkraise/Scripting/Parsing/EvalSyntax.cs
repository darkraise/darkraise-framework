namespace Darkraise.Scripting.Parsing;

/// <summary>What the text of a direct eval may contain, by the place of the call.</summary>
internal sealed record EvalSyntax(
    bool Strict,
    bool AllowSuperProperty,
    bool AllowSuperCall,
    bool AllowNewTarget,
    bool InClassInitializer
)
{
    // An indirect eval's text, which is a script's.
    public static EvalSyntax Global { get; } = new(false, false, false, false, false);
}

/// <summary>
/// Where compiled code keeps a binding: an import by its place among the module's, any other by its slot in an environment, which
/// is counted from the outermost.
/// </summary>
internal readonly record struct EvalPlace(bool IsImport, int Index, int Environment);

/// <summary>A name that the text of a direct eval sees around it.</summary>
internal readonly record struct EvalName(BindingKind Kind, bool StartsUnbound, bool IsLexical, EvalPlace Place);

/// <summary>A scope around a direct eval, kept with the compiled code so that the text can be compiled when it comes.</summary>
internal sealed class EvalScope(ScopeKind kind, EvalScope? parent)
{
    // About what a name takes in the table.
    private const int NameBytes = 80;

    public ScopeKind Kind { get; } = kind;

    public EvalScope? Parent { get; } = parent;

    // Where an eval's variables go (Scope.HoldsVariables).
    public bool HoldsVariables { get; init; }

    public bool SimpleCatchParameter { get; init; }

    // The scope of parameters that hold expressions: an eval among them declares none of their names.
    public bool RefusesVariables { get; init; }

    // The object asked after the scope's own names (Scope.Object).
    public EvalPlace? Object { get; init; }

    public Dictionary<string, EvalName> Names { get; } = new(StringComparer.Ordinal);

    public void Add(string name, EvalName place)
    {
        Runtime.Heap.Allocate(NameBytes);
        Names[name] = place;
    }
}

/// <summary>The place of a call that is a direct eval when it calls the real <c>eval</c>.</summary>
internal sealed class EvalSite
{
    public required EvalSyntax Syntax { get; init; }

    // Null at a script's top level, outside every block that declares something.
    public EvalScope? Scope { get; init; }

    // The environments live at the call.
    public int Environments { get; init; }

    // The function whose `this` it is: null for a script's top level.
    public EvalThis? This { get; init; }
}

/// <summary>Where the function around a direct eval keeps what is its own, as it does for its arrow functions.</summary>
internal sealed record EvalThis(
    bool IsDerived,
    string ClassName,
    string? Initializer,
    EvalPlace This,
    EvalPlace NewTarget,
    EvalPlace? Callee
);
