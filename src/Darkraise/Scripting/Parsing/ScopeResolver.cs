using Darkraise.Scripting.Runtime;

namespace Darkraise.Scripting.Parsing;

/// <summary>
/// Binds every identifier of a parsed program to the binding it names, or to none for a global, once every declaration
/// is known (declarations hoist). It marks the bindings inner functions capture, the functions whose implicit
/// <c>arguments</c> is used, and where <c>this</c> is used and captured; it sets each scope's parent and owning function
/// from the tree. It recurses once per tree level, which the parser bounded.
/// </summary>
internal sealed class ScopeResolver
{
    private readonly ScriptProgram _program;
    private readonly List<Scope> _scopes = [];
    private readonly List<FunctionNode> _functions = [];

    // The names around an eval's text, and the bindings that stand for those it used.
    private readonly EvalScope? _outside;
    private readonly Dictionary<EvalScope, Scope> _outsideScopes = [];

    private bool _hasDirectEval;

    private ScopeResolver(ScriptProgram program, EvalScope? outside)
    {
        _program = program;
        _outside = outside;
    }

    public static void Resolve(ScriptProgram program, EvalScope? outside = null)
    {
        var resolver = new ScopeResolver(program, outside);
        resolver.Visit(program);
        // What a direct eval may declare or read is known only now, and names before it are read otherwise for it.
        if (resolver._hasDirectEval)
            new ScopeResolver(program, outside).Visit(program);
    }

    private FunctionNode? Current => _functions.Count > 0 ? _functions[^1] : null;

    private void Push(Scope scope)
    {
        scope.Parent = _scopes.Count > 0 ? _scopes[^1] : null;
        if (scope.Kind != ScopeKind.Function)
            scope.Function = Current;
        _scopes.Add(scope);
    }

    private void Pop() => _scopes.RemoveAt(_scopes.Count - 1);

    private void Visit(Node? node)
    {
        Heap.Step();
        Interpreter.EnsureStack();
        switch (node)
        {
            case null:
                return;
            case ScriptProgram program:
                Push(program.Scope);
                VisitAll(program.Body);
                Pop();
                return;
            case FunctionDeclaration declaration:
                Visit(declaration.Function.Name);
                VisitFunction(declaration.Function, resolveName: false);
                return;
            case FunctionExpression expression:
                VisitFunction(expression.Function, resolveName: true);
                return;
            case ClassDeclaration declaration:
                Visit(declaration.Class.Name);
                VisitClass(declaration.Class, bindName: false);
                return;
            case ClassExpression expression:
                VisitClass(expression.Class, bindName: true);
                return;
            case BlockStatement { Scope: { } scope } block:
                Push(scope);
                VisitAll(block.Body);
                Pop();
                return;
            case ForStatement { Scope: { } scope } loop:
                Push(scope);
                VisitChildren(loop);
                Pop();
                return;
            case ForInOfStatement loop:
                if (loop.Scope is not null)
                    Push(loop.Scope);
                VisitChildren(loop);
                if (loop.Left is Expression target)
                    NoteAssigned(target);
                if (loop.Scope is not null)
                    Pop();
                return;
            case WithStatement with:
                Visit(with.Object);
                Push(with.Scope);
                Visit(with.Body);
                Pop();
                return;
            case CallExpression { Eval: not null } call:
                VisitChildren(call);
                NoteDirectEval(call);
                return;
            case CatchClause clause:
                Push(clause.Scope);
                Visit(clause.Parameter);
                VisitAll(clause.Body.Body);
                Pop();
                return;
            case SwitchStatement { Scope: { } scope } switchStatement:
                Visit(switchStatement.Discriminant);
                Push(scope);
                foreach (SwitchCase @case in switchStatement.Cases)
                    Visit(@case);
                Pop();
                return;
            case Identifier identifier:
                Bind(identifier);
                return;
            case AssignmentExpression assignment:
                VisitChildren(assignment);
                NoteAssigned(assignment.Target);
                return;
            case UpdateExpression update:
                VisitChildren(update);
                NoteAssigned(update.Argument);
                return;
            case ThisExpression or SuperExpression or NewTargetExpression:
                MarkThis();
                return;
            default:
                VisitChildren(node);
                return;
        }
    }

    private void VisitAll<T>(List<T> nodes)
        where T : Node
    {
        foreach (T node in nodes)
            Visit(node);
    }

    private void VisitChildren(Node node)
    {
        node.ShowChildren(_children ??= new ChildVisitor(this));
    }

    private ChildVisitor? _children;

    private sealed class ChildVisitor(ScopeResolver resolver) : NodeVisitor
    {
        public override void Take(Node? child) => resolver.Visit(child);
    }

    private void VisitFunction(FunctionNode function, bool resolveName)
    {
        if (function.NameScope is { } nameScope)
        {
            Push(nameScope);
            if (resolveName)
                Visit(function.Name);
        }
        _functions.Add(function);
        if (function is { IsEval: true, Strict: false })
            function.EvalVariables ??= function.Scope.TakeVariables();
        function.Scope.Function = function;
        Push(function.Scope);
        foreach (Expression parameter in function.Parameters)
            Visit(parameter);
        Visit(function.Rest);
        if (
            !function.IsArrow
            && !function.IsModule
            && (function.BodyScope ?? function.Scope).Find("arguments") is { Kind: BindingKind.Var } declared
        )
            // `var arguments` starts as the arguments object.
            function.ArgumentsBinding ??=
                function.BodyScope is null ? declared
                : function.Scope.Find("arguments") is null ? function.Scope.Add("arguments", BindingKind.Arguments)
                : null;
        if (function.BodyScope is not null)
            Push(function.BodyScope);
        if (function.Body is not null)
            VisitAll(function.Body.Body);
        Visit(function.ExpressionBody);
        if (function.BodyScope is not null)
            Pop();
        MapArguments(function);
        Pop();
        _functions.RemoveAt(_functions.Count - 1);
        if (function.NameScope is not null)
            Pop();
    }

    // Where no script could tell the difference, `arguments` holds values of its own.
    private static void MapArguments(FunctionNode function)
    {
        if (function.Strict || !function.HasSimpleParameters || function.ArgumentsBinding is null)
            return;
        Heap.Step(function.Parameters.Count + function.Scope.HoistedFunctions.Length);
        List<Binding> parameters =
        [
            .. function
                .Parameters.OfType<Identifier>()
                .Select(static parameter => parameter.Binding!)
                .Where(binding => ReferenceEquals(binding.Scope, function.Scope)),
        ];
        var names = parameters.Select(static parameter => parameter.Name).ToHashSet(StringComparer.Ordinal);
        bool isReplaced = false;
        foreach (FunctionNode own in function.Scope.HoistedFunctions)
            isReplaced |= names.Contains(own.Name!.Name);
        if (
            !function.Scope.IsFindable
            && !function.AssignsArguments
            && !isReplaced
            && !parameters.Exists(static binding => binding.IsAssigned)
        )
            return;
        function.MapsArguments = true;
        foreach (Binding parameter in parameters)
            parameter.Captured = true;
    }

    private static void NoteAssigned(Node? target)
    {
        switch (target)
        {
            case Identifier { Binding: { } binding }:
                binding.IsAssigned = true;
                break;
            case MemberExpression { Object: Identifier { Binding: { Name: "arguments", Scope: { Function: { } function } } } }:
                function.AssignsArguments = true;
                break;
            case AssignmentPattern assignment:
                NoteAssigned(assignment.Target);
                break;
            case ArrayPattern array:
                foreach (Expression? element in array.Elements)
                    NoteAssigned(element);
                NoteAssigned(array.Rest);
                break;
            case ObjectPattern obj:
                foreach (PatternProperty property in obj.Properties)
                    NoteAssigned(property.Value);
                NoteAssigned(obj.Rest);
                break;
        }
    }

    // A class expression's name is its inner binding; a declaration's was bound in the outer scope.
    private void VisitClass(ClassNode node, bool bindName)
    {
        Push(node.Scope);
        if (bindName)
            Visit(node.Name);
        node.Scope.HidesPrivateNames = true;
        Visit(node.SuperClass);
        node.Scope.HidesPrivateNames = false;
        foreach (ClassMember member in node.Members)
        {
            if (member.Computed)
                Visit(member.Key);
            FunctionNode? function = member switch
            {
                ClassMethod method => method.Function,
                ClassField field => field.Initializer,
                StaticBlock block => block.Function,
                _ => null,
            };
            if (function is not null)
                VisitFunction(function, resolveName: false);
        }
        if (node.Initializer is not null)
            VisitFunction(node.Initializer, resolveName: false);
        Pop();
    }

    // The eval's text may read every name around the call, `this` and `arguments`, and in sloppy code declare variables of the
    // function.
    private void NoteDirectEval(CallExpression call)
    {
        _hasDirectEval = true;
        call.EvalScope = _scopes[^1];
        MarkThis();
        for (int i = _scopes.Count - 1; i >= 0 && !_scopes[i].IsFindable; i--)
        {
            Scope scope = _scopes[i];
            if (scope.Kind == ScopeKind.Program)
                break;
            if (scope is { Kind: ScopeKind.Function, Function: { IsArrow: false, IsModule: false } function })
                function.ArgumentsBinding ??= scope.Find("arguments") is null
                    ? scope.Add("arguments", BindingKind.Arguments)
                    : null;
            Heap.Step(scope.Bindings.Count);
            scope.KeepFindable();
        }
        if (
            !call.Eval!.Strict
            && _scopes.FindLast(static scope => scope.HoldsVariables) is { Kind: not ScopeKind.Program } variables
        )
            variables.AddObject();
    }

    private void Bind(Identifier identifier)
    {
        string name = identifier.Name;
        List<Binding>? objects = null;
        identifier.Objects = null;
        Heap.Step(_scopes.Count);
        for (int i = _scopes.Count - 1; i >= 0; i--)
        {
            Scope scope = _scopes[i];
            Binding? binding = scope.HidesPrivateNames && name[0] == '#' ? null : scope.Find(name);
            if (
                binding is null
                && name == "arguments"
                && scope.Kind == ScopeKind.Function
                && scope.Function is { IsArrow: false, IsModule: false }
            )
            {
                FunctionNode function = scope.Function;
                binding = function.ArgumentsBinding ??= scope.Add("arguments", BindingKind.Arguments);
            }
            if (binding is null)
            {
                if (scope.Object is { } names && name[0] != '#')
                {
                    if (scope.Function != Current)
                        names.Captured = true;
                    (objects ??= []).Add(names);
                }
                continue;
            }
            identifier.Binding = binding;
            if (binding.Scope.Kind != ScopeKind.Program && binding.Scope.Function != Current)
                binding.Captured = true;
            identifier.Objects = Kept(objects);
            return;
        }
        if (BindOutside(identifier, ref objects))
            return;
        if (name[0] == '#')
        {
            throw new ScriptSyntaxException(
                ScriptErrorKind.Syntax,
                $"Private field '{name}' must be declared in an enclosing class",
                identifier.Line,
                identifier.Column
            );
        }
        identifier.Binding = null;
        identifier.Objects = Kept(objects);
    }

    // Looks for the name around the eval whose text this is; false for a global's.
    private bool BindOutside(Identifier identifier, ref List<Binding>? objects)
    {
        string name = identifier.Name;
        for (EvalScope? scope = _outside; scope is not null; scope = scope.Parent)
        {
            Heap.Step();
            if (scope.Names.TryGetValue(name, out EvalName found))
            {
                Scope own = ScopeOf(scope);
                identifier.Binding =
                    own.Find(name) ?? own.Add(name, found.Kind, startsUnbound: found.StartsUnbound, place: found.Place);
                identifier.Objects = Kept(objects);
                return true;
            }
            if (scope.Object is { } place && name[0] != '#')
                (objects ??= []).Add(ScopeOf(scope).AddObject(place));
        }
        return false;
    }

    // Counted here: a text of names inside many objects would hold far more than itself before any of it is compiled.
    private static Binding[]? Kept(List<Binding>? objects)
    {
        if (objects is null)
            return null;
        Heap.Allocate(Heap.HeaderBytes + 8L * objects.Count);
        return [.. objects];
    }

    private Scope ScopeOf(EvalScope outside)
    {
        if (!_outsideScopes.TryGetValue(outside, out Scope? scope))
            _outsideScopes[outside] = scope = new Scope(outside.Kind, null, null);
        return scope;
    }

    // `this` (and super and new.target, which go with it) belongs to the nearest function that is not an arrow; the
    // arrows on the way capture it.
    private void MarkThis()
    {
        for (int i = _functions.Count - 1; i >= 0; i--)
        {
            FunctionNode function = _functions[i];
            if (!function.IsArrow)
            {
                function.UsesThis = true;
                return;
            }
            function.CapturesThis = true;
        }
        _program.UsesThis = true;
    }
}
