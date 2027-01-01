using Darkraise.Scripting.Parsing;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Scripting.Compiling;

// Names that an object is asked for before their binding: in a `with` statement, and where a direct eval may have declared a
// variable. Any other name goes straight to its binding.
internal sealed partial class Compiler
{
    private void EmitIdentifierLoad(Identifier identifier)
    {
        if (identifier.Objects is null)
            EmitBindingLoad(identifier);
        else
            EmitNameLoad(identifier);
    }

    private void EmitNameLoad(Identifier identifier) =>
        EmitWithObjects(identifier, OpCode.LoadName, 0, () => EmitBindingLoad(identifier));

    private void EmitBindingLoad(Identifier identifier)
    {
        // The global property is read-only and not configurable: always undefined.
        if (identifier.Binding is null && identifier.Name == "undefined")
            Code.Emit(OpCode.PushUndefined, 1);
        else
            EmitLoad(LocationOf(identifier.Binding, identifier.Name), identifier.Binding, identifier.Name);
    }

    private void EmitTypeofGlobal(Identifier identifier)
    {
        if (identifier.Binding is null && identifier.Name == "undefined")
            EmitString("undefined");
        else
            Code.Emit(OpCode.TypeofGlobal, 1, KeyIndex(identifier.Name));
    }

    // Leaves the function, then the `this` of a call without an object.
    private void EmitBindingCallee(Identifier identifier)
    {
        EmitBindingLoad(identifier);
        // A handler attribute's `submit()` calls the form's method on the form.
        if (identifier.Binding is null && _source.Scope is not null)
            Code.Emit(OpCode.LoadScopeThis, 1, KeyIndex(identifier.Name));
        else
            Code.Emit(OpCode.PushUndefined, 1);
    }

    // Pops the value into the name.
    private void EmitIdentifierStore(Identifier identifier, bool initialize)
    {
        if (identifier.Objects is null)
            EmitStore(LocationOf(identifier.Binding, identifier.Name), initialize, identifier.Binding);
        else
            EmitNameStore(identifier, initialize);
    }

    private void EmitNameStore(Identifier identifier, bool initialize) =>
        EmitWithObjects(
            identifier,
            OpCode.StoreName,
            -2,
            () => EmitStore(LocationOf(identifier.Binding, identifier.Name), initialize, identifier.Binding)
        );

    // Asks each object for the name with `op`, which changes the stack by `change` when it has it, and `then` goes on from there;
    // `otherwise` is for the binding.
    private void EmitWithObjects(Identifier identifier, OpCode op, int change, Action otherwise, Action? then = null)
    {
        if (identifier.Objects is not { } objects)
        {
            otherwise();
            return;
        }
        var end = new Emitter.Label();
        int key = KeyIndex(identifier.Name);
        foreach (Binding names in objects)
        {
            var next = new Emitter.Label();
            EmitLoad(LocationOf(names, names.Name), names, names.Name);
            Code.Jump(op, change, next, -1, key, names.Scope.Kind == ScopeKind.With ? 1 : 0);
            then?.Invoke();
            Code.Jump(OpCode.Jump, 0, end);
            Code.Mark(next);
        }
        otherwise();
        Code.Mark(end);
    }

    private void CompileWith(WithStatement statement)
    {
        CompileExpression(statement.Object);
        Code.At(statement.Object.Start);
        Code.Emit(OpCode.ToNames, 0);
        bool pushed = EnterScope(statement.Scope);
        Binding names = statement.Scope.Object!;
        EmitStore(LocationOf(names, names.Name));
        CompileStatement(statement.Body);
        ExitScope(pushed);
    }

    // Direct eval.

    private readonly Dictionary<Scope, EvalScope> _evalScopes = [];

    // Stands for each environment around an eval's text, which get no more slots.
    private static readonly EnvironmentInfo Outside = new();

    // What is around the text of the eval being compiled.
    private EvalScope? _outside;

    private void EmitEvalCall(CallExpression call, bool spread, int text)
    {
        FunctionBuilder owner = ThisOwner();
        _f.EvalSites.Add(
            new EvalSite
            {
                Syntax = call.Eval!,
                Scope = EvalScopeOf(call.EvalScope),
                Environments = _environments.Count,
                This = owner.Node is null
                    ? null
                    : new EvalThis(
                        owner.IsDerived,
                        owner.ClassName,
                        owner.Initializer?.Name,
                        PlaceOf(owner.ThisLocation!.Value),
                        PlaceOf(owner.NewTargetLocation!.Value),
                        owner.CalleeLocation is { } callee ? PlaceOf(callee) : null
                    ),
            }
        );
        int count = spread ? -1 : call.Arguments.Count;
        Code.Emit(OpCode.CallEval, spread ? -2 : -count - 1, count, text, _f.EvalSites.Count - 1);
    }

    private static EvalPlace PlaceOf(Location location) =>
        new(location.Kind == LocationKind.Import, location.Index, location.Environment);

    private EvalScope? EvalScopeOf(Scope? innermost)
    {
        var missing = new Stack<Scope>();
        EvalScope? around = _outside;
        for (Scope? scope = innermost; scope is not null && scope.Kind != ScopeKind.Program; scope = scope.Parent)
        {
            if (_evalScopes.TryGetValue(scope, out EvalScope? known))
            {
                around = known;
                break;
            }
            missing.Push(scope);
        }
        while (missing.TryPop(out Scope? scope))
        {
            var made = new EvalScope(scope.Kind, around)
            {
                HoldsVariables = scope.HoldsVariables,
                SimpleCatchParameter = scope.SimpleCatchParameter,
                RefusesVariables = scope is { Kind: ScopeKind.Function, Function.HasParameterExpressions: true },
                Object = scope.Object is { } names ? PlaceOf(LocationOf(names, names.Name)) : null,
            };
            _source.Kept.Bytes += Heap.ObjectBytes + (long)EvalScope.NameBytes * scope.Bindings.Count;
            foreach (Binding binding in scope.Bindings)
            {
                if (binding.Kind != BindingKind.Object)
                    made.Add(
                        binding.Name,
                        new EvalName(
                            binding.Kind,
                            binding.StartsUnbound,
                            binding.IsLexical,
                            PlaceOf(LocationOf(binding, binding.Name))
                        )
                    );
            }
            _evalScopes.Add(scope, made);
            around = made;
        }
        return around;
    }

    // The code of an eval's text: of a direct one at a place, or of an indirect one, which is global code.
    public static EvalCode CompileEval(ScriptProgram program, ScriptSource source, EvalSite? site) =>
        new Compiler(source).CompileEvalText(program, site);

    private EvalCode CompileEvalText(ScriptProgram program, EvalSite? site)
    {
        _outside = site?.Scope;
        for (int i = 0; i < site?.Environments; i++)
            _environments.Add(Outside);
        // It stands for the function around the eval, for `this` and what goes with it.
        FunctionKind kind = site?.This?.IsDerived == true ? FunctionKind.DerivedConstructor : FunctionKind.Normal;
        _f = new FunctionBuilder(site?.This is null ? null : new FunctionNode(null, kind, isAsync: false), null, strict: false);
        if (site?.This is { } own)
        {
            _f.ThisLocation = LocationAt(own.This);
            _f.NewTargetLocation = LocationAt(own.NewTarget);
            _f.CalleeLocation = own.Callee is { } callee ? LocationAt(callee) : null;
            _f.ClassName = own.ClassName;
            _f.Initializer = own.Initializer is { } name ? OutsideBinding(name) : null;
        }
        FunctionNode node = ((FunctionExpression)((ExpressionStatement)program.Body[0]).Expression).Function;
        return new EvalCode
        {
            Code = CompileFunction(node, ""),
            VarNames = _globalVariables,
            BlockNames = _globalBlockNames,
            FunctionNames = _globalFunctions,
        };
    }

    private static Location LocationAt(EvalPlace place) =>
        new(place.IsImport ? LocationKind.Import : LocationKind.Environment, place.Index, place.Environment);

    private Binding? OutsideBinding(string name)
    {
        for (EvalScope? scope = _outside; scope is not null; scope = scope.Parent)
        {
            if (scope.Names.TryGetValue(name, out EvalName found))
                return new Scope(scope.Kind, null, null).Add(name, found.Kind, place: found.Place);
        }
        return null;
    }

    // Where the variables of an eval of sloppy code are, by their names: a binding of the function around it, its object of such
    // variables, or the global object.
    private enum VariableKind
    {
        Binding,
        Object,
        Global,
    }

    private Dictionary<Binding, (VariableKind Kind, EvalPlace Place)>? _evalVariables;
    private readonly List<string> _globalVariables = [];
    private readonly List<string> _globalBlockNames = [];
    private readonly List<string> _globalFunctions = [];

    private void EmitEvalVariables(FunctionNode node)
    {
        _evalVariables = [];
        foreach (Binding variable in node.EvalVariables!)
        {
            if (VariableAt(variable) is not { } at)
                continue;
            _evalVariables.Add(variable, at);
            if (at.Kind == VariableKind.Global)
                (
                    variable.IsFromBlock ? _globalBlockNames
                    : variable.Kind == BindingKind.Function ? _globalFunctions
                    : _globalVariables
                ).Add(variable.Name);
            else if (at.Kind == VariableKind.Object)
            {
                Code.Emit(OpCode.PushEmpty, 1);
                EmitVariableStore(variable, at);
            }
        }
        var functions = node.EvalVariables!.ToDictionary(static variable => variable.Name, StringComparer.Ordinal);
        foreach (FunctionNode function in node.Scope.HoistedFunctions)
        {
            Binding variable = functions[function.Name!.Name];
            Code.At(function.Start);
            EmitClosure(function, variable.Name);
            (VariableKind Kind, EvalPlace Place) at = _evalVariables[variable];
            if (at.Kind == VariableKind.Global)
                Code.Emit(OpCode.DeclareGlobalFunction, -1, KeyIndex(variable.Name));
            else
                EmitVariableStore(variable, at);
        }
    }

    // Null for a block's function whose name is taken on the way: it stays in its block.
    private (VariableKind Kind, EvalPlace Place)? VariableAt(Binding variable)
    {
        for (EvalScope? scope = _outside; scope is not null; scope = scope.Parent)
        {
            Heap.Step();
            bool isFound = scope.Names.TryGetValue(variable.Name, out EvalName found);
            bool isTaken = scope.HoldsVariables
                ? isFound && (scope.RefusesVariables || found.IsLexical)
                : isFound && !(found.Kind == BindingKind.CatchParameter && scope.SimpleCatchParameter);
            if (isTaken)
                return variable.IsFromBlock
                    ? null
                    : throw new ScriptSyntaxException(
                        ScriptErrorKind.Syntax,
                        $"Identifier '{variable.Name}' has already been declared",
                        1,
                        1
                    );
            if (scope.HoldsVariables)
                return isFound ? (VariableKind.Binding, found.Place) : (VariableKind.Object, scope.Object!.Value);
        }
        return (VariableKind.Global, default);
    }

    private void EmitVariableStore(Binding variable, (VariableKind Kind, EvalPlace Place) at)
    {
        int key = KeyIndex(variable.Name);
        if (at.Kind == VariableKind.Global)
            Code.Emit(OpCode.StoreGlobalVar, -1, key);
        else if (at.Kind == VariableKind.Binding)
            EmitStore(LocationAt(at.Place));
        else
            Code.Emit(OpCode.DeclareVariable, -1, _environments.Count - 1 - at.Place.Environment, at.Place.Index, key);
    }
}
