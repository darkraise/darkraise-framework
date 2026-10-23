namespace Darkraise.Games.DontStarve.Lua;

using System.Runtime.CompilerServices;

/// <summary>
/// Walks one syntax tree in source order with scopes for locals, parameters and upvalues, flowing values through
/// assignments. An entity accumulates events as statements run, so its state at a point is what came before it;
/// branches are not split (a component added in any branch counts after it, and a call inside an if still counts),
/// except that everything after `if not TheWorld.ismastersim then return ... end` is marked server only.
/// Every function body is walked where it is defined, so a nested function sees its enclosing function's parameters as
/// captures — which is how MakePlayerCharacter's summary learns that its nested fn calls common_postinit before the
/// split and master_postinit after it.
/// </summary>
internal sealed class LuaFileWalker
{
    private const int KeyTreeDepth = 12;

    private static readonly string[] KeyRoots = ["TUNING", "STRINGS"];

    private readonly string _modulePath;
    private readonly bool _keepScopes;
    private readonly Dictionary<int, LuaComment> _standaloneByEndLine = new();
    private readonly List<FunctionValue> _functions = [];
    private readonly Dictionary<string, LuaValue> _globals = new(StringComparer.Ordinal);
    private readonly List<ClassValue> _classes = [];
    private readonly List<CallSite> _callSites = [];
    private readonly List<string> _modImports = [];
    private readonly LuaHarvest _harvest = new();
    private Frame _frame;
    private Scope _scope = new(null);
    private bool _probe;
    private Scope? _probeScope;

    public LuaFileWalker(string modulePath, List<LuaComment> comments, bool keepScopes)
    {
        _modulePath = modulePath;
        _keepScopes = keepScopes;
        foreach (var comment in comments)
        {
            if (comment.Standalone)
                _standaloneByEndLine[comment.EndLine] = comment;
        }
        _frame = new Frame(NewMain(), null);
    }

    private sealed class Frame(FunctionValue function, ClassValue? constructorOf)
    {
        public FunctionValue Function { get; } = function;

        public ClassValue? ConstructorOf { get; } = constructorOf;

        public bool ServerSplit { get; set; }
    }

    private FunctionValue NewMain() =>
        new()
        {
            ModulePath = _modulePath,
            Parameters = [],
            Line = 0,
            EndLine = int.MaxValue,
            BodyLine = 0,
            BodyColumn = 0,
            Name = "main",
        };

    public LuaFileAnalysis Run(LuaChunk chunk, string[] lines)
    {
        var main = _frame.Function;
        _scope = new Scope(null);
        var topLevel = new List<TopLevelMark>();
        if (_keepScopes)
            topLevel.Add(TopLevelMark.Take(0, 0, _scope));
        foreach (var statement in chunk.Body.Statements)
        {
            WalkStatement(statement);
            if (_keepScopes)
                topLevel.Add(TopLevelMark.Take(statement.EndLine, statement.EndColumn, _scope));
        }
        HarvestKeyTables();
        return new LuaFileAnalysis(
            _modulePath,
            chunk.Errors.Count,
            _modImports,
            lines,
            main,
            _functions,
            _globals,
            _classes,
            _callSites,
            _harvest,
            topLevel
        );
    }

    /// <summary>Walks a truncated text (a function body up to the caret's line) from <paramref name="initial"/> and
    /// returns what is visible at its end: inside the innermost block still open when the text ran out.</summary>
    public ScopeMark RunProbe(LuaChunk chunk, Scope initial)
    {
        _probe = true;
        _scope = new Scope(initial);
        WalkBlock(chunk.Body, newScope: false);
        return (_probeScope ?? _scope).Mark();
    }

    internal static string NormalizeModulePath(string path)
    {
        string normalized = path.Replace('\\', '/').Replace('.', '/');
        return normalized.EndsWith("/lua", StringComparison.OrdinalIgnoreCase) ? normalized[..^4] : normalized;
    }

    private static bool IsEngineName(string name) => name.Length > 0 && char.IsAsciiLetterUpper(name[0]);

    private static string Unprefixed(string name) =>
        name.StartsWith("GLOBAL.", StringComparison.Ordinal) ? name["GLOBAL.".Length..]
        : name.StartsWith("env.", StringComparison.Ordinal) ? name["env.".Length..]
        : name;

    // DST names its shared constructors and factories MakeX; a lower-case global such as table.sort is a library call.
    private static bool IsFactoryName(string dotted)
    {
        int dot = dotted.LastIndexOf('.');
        return dot + 1 < dotted.Length && char.IsAsciiLetterUpper(dotted[dot + 1]);
    }

    private static string? TextArg(List<LuaValue> arguments, int index) =>
        index < arguments.Count && arguments[index].Kind == ValueKind.Text ? arguments[index].Name : null;

    private static FunctionValue? FunctionArg(List<LuaValue> arguments, int index) =>
        index < arguments.Count && arguments[index].Kind == ValueKind.Function ? arguments[index].Function : null;

    private static EntityValue? EntityOf(LuaValue value) =>
        value.Kind switch
        {
            ValueKind.Entity => value.Entity,
            ValueKind.Param => value.Function!.ParamEntity(value.ParamIndex),
            _ => null,
        };

    private string? DocAbove(int line)
    {
        List<string>? lines = null;
        int at = line - 1;
        while (_standaloneByEndLine.TryGetValue(at, out var comment))
        {
            (lines ??= []).Insert(0, comment.Text.Trim().TrimStart('-').Trim());
            at = comment.Line - 1;
        }
        return lines is null ? null : string.Join("\n", lines);
    }

    private void WalkBlock(LuaBlock block, bool newScope = true)
    {
        var saved = _scope;
        if (newScope)
            _scope = new Scope(_scope);
        foreach (var statement in block.Statements)
            WalkStatement(statement);
        if (_probe && block.ReachesEnd && _probeScope is null)
            _probeScope = _scope;
        _scope = saved;
    }

    private void WalkLoopBody(LuaBlock body, List<string> names)
    {
        var saved = _scope;
        _scope = new Scope(_scope);
        foreach (string name in names)
            _scope.Declare(name, LuaValue.Unknown);
        WalkBlock(body, newScope: false);
        _scope = saved;
    }

    private void WalkStatement(LuaStatement statement)
    {
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
            return;
        switch (statement)
        {
            case LocalStatement local:
                WalkLocal(local);
                break;
            case LocalFunctionStatement localFunction:
            {
                _scope.Declare(localFunction.Name, LuaValue.Unknown);
                var fn = WalkFunction(localFunction.Function, localFunction.Name, localFunction.Line, null);
                _scope.TrySet(localFunction.Name, LuaValue.OfFunction(fn));
                break;
            }
            case FunctionStatement function:
                WalkFunctionStatement(function);
                break;
            case AssignStatement assign:
                WalkAssign(assign);
                break;
            case CallStatement call:
                Evaluate(call.Call);
                break;
            case DoStatement doStatement:
                WalkBlock(doStatement.Body);
                break;
            case WhileStatement whileStatement:
                Evaluate(whileStatement.Condition);
                WalkBlock(whileStatement.Body);
                break;
            case RepeatStatement repeat:
                WalkBlock(repeat.Body);
                Evaluate(repeat.Condition);
                break;
            case IfStatement ifStatement:
                WalkIf(ifStatement);
                break;
            case NumericForStatement numericFor:
                Evaluate(numericFor.Start);
                Evaluate(numericFor.Limit);
                if (numericFor.Step is not null)
                    Evaluate(numericFor.Step);
                WalkLoopBody(numericFor.Body, [numericFor.Variable]);
                break;
            case GenericForStatement genericFor:
                EvaluateList(genericFor.Iterators);
                WalkLoopBody(genericFor.Body, genericFor.Names);
                break;
            case ReturnStatement returnStatement:
                WalkReturn(returnStatement);
                break;
            default:
                break;
        }
    }

    private void WalkIf(IfStatement statement)
    {
        foreach (var clause in statement.Clauses)
        {
            Evaluate(clause.Condition);
            WalkBlock(clause.Body);
        }
        if (statement.Else is not null)
            WalkBlock(statement.Else);
        if (IsServerSplit(statement))
            _frame.ServerSplit = true;
    }

    private static bool IsServerSplit(IfStatement statement) =>
        statement.Clauses.Count == 1
        && statement.Else is null
        && statement.Clauses[0].Condition
            is UnaryExpression
            {
                Operator: LuaTokenKind.Not,
                Operand: MemberExpression { Name: "ismastersim", Target: NameExpression { Name: "TheWorld" } },
            }
        && statement.Clauses[0].Body.Statements.Count > 0
        && statement.Clauses[0].Body.Statements[^1] is ReturnStatement;

    private void WalkLocal(LocalStatement statement)
    {
        var values = EvaluateList(statement.Values);
        for (int i = 0; i < statement.Names.Count; i++)
        {
            var value = i < values.Count ? values[i] : LuaValue.Unknown;
            Name(value, statement.Names[i], statement.Line);
            if (statement.Names[i] == "env" && value.Table is { } env && IsEnvironmentBuilder())
            {
                foreach (var (key, field) in env.Fields)
                    HarvestEnvironment(key, field);
            }
            _scope.Declare(statement.Names[i], value);
        }
    }

    private bool IsEnvironmentBuilder() => _frame.Function.Name is "CreateEnvironment" or "InsertPostInitFunctions";

    private void HarvestEnvironment(string name, LuaValue value) =>
        _harvest.ModEnvironment[name] = value.Kind == ValueKind.Function ? [.. value.Function!.Parameters] : null;

    private void Name(LuaValue value, string name, int line)
    {
        if (value.Kind == ValueKind.Function && value.Function!.Name is null)
            value.Function.Name = name;
        if (value.Kind == ValueKind.Class && value.Class!.Name is null)
        {
            value.Class.Name = name;
            value.Class.Doc ??= DocAbove(line);
        }
    }

    private void WalkFunctionStatement(FunctionStatement statement)
    {
        string last = statement.NamePath[^1];
        if (statement.NamePath.Count == 1)
        {
            var fn = WalkFunction(statement.Function, last, statement.Line, null);
            AssignName(last, LuaValue.OfFunction(fn));
            return;
        }
        var target = LookupName(statement.NamePath[0]);
        for (int i = 1; i < statement.NamePath.Count - 1; i++)
            target = Member(target, statement.NamePath[i]);
        LuaValue? self = statement.IsMethod ? (target.Kind == ValueKind.Class ? target : LuaValue.Unknown) : null;
        var method = WalkFunction(statement.Function, last, statement.Line, self);
        StoreMember(target, last, LuaValue.OfFunction(method), statement.Line);
    }

    private void WalkAssign(AssignStatement statement)
    {
        var values = EvaluateList(statement.Values);
        for (int i = 0; i < statement.Targets.Count; i++)
        {
            var value = i < values.Count ? values[i] : LuaValue.Unknown;
            switch (statement.Targets[i])
            {
                case NameExpression name:
                    Name(value, name.Name, statement.Line);
                    AssignName(name.Name, value);
                    break;
                case MemberExpression member:
                    if (member.Target is NameExpression { Name: "env" } && IsEnvironmentBuilder())
                        HarvestEnvironment(member.Name, value);
                    StoreMember(Evaluate(member.Target), member.Name, value, statement.Line);
                    break;
                case IndexExpression index:
                {
                    var target = Evaluate(index.Target);
                    var key = Evaluate(index.Key);
                    if (key.Kind == ValueKind.Text)
                        StoreMember(target, key.Name, value, statement.Line);
                    break;
                }
            }
        }
    }

    private void WalkReturn(ReturnStatement statement)
    {
        var values = EvaluateList(statement.Values);
        if (values.Count > 0 && values[0].Kind != ValueKind.Unknown)
            _frame.Function.Returns = values[0];
    }

    private FunctionValue WalkFunction(
        FunctionExpression syntax,
        string? name,
        int statementLine,
        LuaValue? self,
        ClassValue? constructorOf = null
    )
    {
        var fn = new FunctionValue
        {
            ModulePath = _modulePath,
            Parameters = syntax.Parameters,
            IsVararg = syntax.IsVararg,
            IsMethod = self is not null,
            Line = syntax.Line,
            EndLine = syntax.EndLine,
            BodyLine = syntax.BodyLine,
            BodyColumn = syntax.BodyColumn,
            Name = name,
            Doc = DocAbove(statementLine),
        };
        if (_keepScopes)
            fn.Definition = _scope.Mark();
        _functions.Add(fn);
        if (self is not null)
            fn.Bind(0, BindingRank.Declared, self);
        for (int i = 0; i < syntax.Parameters.Count; i++)
        {
            if (syntax.Parameters[i] == "inst")
                fn.Bind(i, BindingRank.Generic, LuaValue.OfEntity(new EntityValue()));
        }
        var savedScope = _scope;
        var savedFrame = _frame;
        _scope = new Scope(_scope);
        _frame = new Frame(fn, constructorOf);
        for (int i = 0; i < syntax.Parameters.Count; i++)
            _scope.Declare(syntax.Parameters[i], i == 0 && self is not null ? self : LuaValue.OfParam(fn, i));
        WalkBlock(syntax.Body, newScope: false);
        _scope = savedScope;
        _frame = savedFrame;
        return fn;
    }

    private LuaValue LookupName(string name) =>
        _scope.TryFind(name, out var value) ? value
        : _globals.TryGetValue(name, out var global) ? global
        : LuaValue.OfGlobal(name);

    private void AssignName(string name, LuaValue value)
    {
        if (_scope.TrySet(name, value))
            return;
        _globals[name] = value;
        if (value.Kind == ValueKind.Function && value.Function!.Key is null)
            value.Function.Key = "G:" + name;
    }

    private void StoreMember(LuaValue target, string name, LuaValue value, int line)
    {
        switch (target.Kind)
        {
            case ValueKind.Class:
            {
                var cls = target.Class!;
                if (ReferenceEquals(_frame.ConstructorOf, cls))
                {
                    cls.AddField(name);
                }
                else if (value.Kind == ValueKind.Function)
                {
                    cls.Methods[name] = value.Function!;
                    value.Function!.Name ??= name;
                }
                break;
            }
            case ValueKind.Table:
                Name(value, name, line);
                target.Table!.Fields[name] = value;
                break;
            case ValueKind.Entity or ValueKind.Param:
                EntityOf(target)!.Events.Add(EntityEvent.FieldSet(name));
                break;
            case ValueKind.Global when KeyRoot(target.Name) is not null:
                HarvestKeyPath(target.Name + "." + name, value);
                break;
            default:
                break;
        }
    }

    private static string? KeyRoot(string dotted)
    {
        foreach (string root in KeyRoots)
        {
            if (dotted == root || dotted.StartsWith(root + ".", StringComparison.Ordinal))
                return root;
        }
        return null;
    }

    private void HarvestKeyPath(string dotted, LuaValue value)
    {
        string[] parts = dotted.Split('.');
        var tree = parts[0] == "TUNING" ? _harvest.Tuning : _harvest.Strings;
        var node = tree;
        for (int i = 1; i < parts.Length; i++)
            node = node.Child(parts[i]);
        if (value.Kind == ValueKind.Table)
            AddTable(node, value.Table!, 0);
    }

    private void HarvestKeyTables()
    {
        if (_globals.TryGetValue("TUNING", out var tuning) && tuning.Kind == ValueKind.Table)
            AddTable(_harvest.Tuning, tuning.Table!, 0);
        if (_globals.TryGetValue("STRINGS", out var strings) && strings.Kind == ValueKind.Table)
            AddTable(_harvest.Strings, strings.Table!, 0);
    }

    private static void AddTable(DstKeyTree node, TableValue table, int depth)
    {
        if (depth > KeyTreeDepth)
            return;
        foreach (var (key, value) in table.Fields)
        {
            var child = node.Child(key);
            if (value.Kind == ValueKind.Table)
                AddTable(child, value.Table!, depth + 1);
        }
    }

    private List<LuaValue> EvaluateList(List<LuaExpression> expressions)
    {
        var values = new List<LuaValue>(expressions.Count);
        foreach (var expression in expressions)
            values.Add(Evaluate(expression));
        return values;
    }

    // The parser bounds nesting, but a suffix or left-associative chain (a.b.c..., 1+1+1...) is a loop there and a
    // left-deep tree here, so its depth is only bounded by the file's length.
    private LuaValue Evaluate(LuaExpression expression)
    {
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
            return LuaValue.Unknown;
        switch (expression)
        {
            case StringExpression text:
                return LuaValue.Text(text.Value);
            case NameExpression name:
                return LookupName(name.Name);
            case MemberExpression member:
                return Member(Evaluate(member.Target), member.Name);
            case IndexExpression index:
            {
                var target = Evaluate(index.Target);
                var key = Evaluate(index.Key);
                return key.Kind == ValueKind.Text ? Member(target, key.Name) : LuaValue.Unknown;
            }
            case CallExpression call:
                return EvaluateCall(call);
            case MethodCallExpression methodCall:
                return EvaluateMethodCall(methodCall);
            case FunctionExpression function:
                return LuaValue.OfFunction(WalkFunction(function, null, function.Line, null));
            case TableExpression table:
                return EvaluateTable(table);
            case ParenExpression paren:
                return Evaluate(paren.Inner);
            case BinaryExpression binary:
            {
                var left = Evaluate(binary.Left);
                var right = Evaluate(binary.Right);
                return binary.Operator switch
                {
                    LuaTokenKind.Or => left.Kind != ValueKind.Unknown ? left : right,
                    LuaTokenKind.And => right,
                    _ => LuaValue.Unknown,
                };
            }
            case UnaryExpression unary:
                Evaluate(unary.Operand);
                return LuaValue.Unknown;
            default:
                return LuaValue.Unknown;
        }
    }

    private LuaValue EvaluateTable(TableExpression syntax)
    {
        var table = new TableValue();
        foreach (var field in syntax.Fields)
        {
            if (field.Key is not null)
                Evaluate(field.Key);
            var value = Evaluate(field.Value);
            string? name = field.Name ?? (field.Key is StringExpression key ? key.Value : null);
            if (name is not null)
            {
                Name(value, name, field.Value.Line);
                table.Fields[name] = value;
            }
        }
        return LuaValue.OfTable(table);
    }

    private static LuaValue Member(LuaValue target, string name)
    {
        switch (target.Kind)
        {
            case ValueKind.Entity or ValueKind.Param:
            {
                var entity = EntityOf(target)!;
                if (name == "components")
                    return LuaValue.ComponentsOf(entity);
                if (name == "entity")
                    return LuaValue.Engine("entity", entity);
                return IsEngineName(name) ? LuaValue.Engine(name, entity) : LuaValue.Unknown;
            }
            case ValueKind.ComponentsTable:
                return LuaValue.OfComponent(name, target.Entity);
            case ValueKind.Class:
                return target.Class!.Methods.TryGetValue(name, out var method) ? LuaValue.OfFunction(method) : LuaValue.Unknown;
            case ValueKind.Table:
                return target.Table!.Fields.TryGetValue(name, out var field) ? field : LuaValue.Unknown;
            case ValueKind.Module:
                return LuaValue.OfModuleMember(target.Name, name);
            case ValueKind.Global:
                return LuaValue.OfGlobal(target.Name + "." + name);
            default:
                return LuaValue.Unknown;
        }
    }

    private LuaValue EvaluateCall(CallExpression call)
    {
        if (call.Callee is NameExpression { Name: "Class" } && !_scope.TryFind("Class", out _))
            return EvaluateClass(call);
        var callee = Evaluate(call.Callee);
        var arguments = EvaluateList(call.Arguments);
        if (callee.Kind == ValueKind.Global && TrySpecialCall(Unprefixed(callee.Name), arguments, call.Line, out var special))
            return special;
        return ApplyCall(callee, arguments, call.Line);
    }

    private LuaValue EvaluateClass(CallExpression call)
    {
        var cls = new ClassValue { ModulePath = _modulePath, Line = call.Line };
        _classes.Add(cls);
        var self = LuaValue.OfClass(cls);
        int constructorIndex = call.Arguments.Count > 0 && call.Arguments[0] is FunctionExpression ? 0 : 1;
        for (int i = 0; i < call.Arguments.Count; i++)
        {
            if (i == constructorIndex && call.Arguments[i] is FunctionExpression constructor)
            {
                cls.Constructor = WalkFunction(constructor, null, constructor.Line, self, cls);
                continue;
            }
            var value = Evaluate(call.Arguments[i]);
            if (i == 0 && constructorIndex == 1)
            {
                if (value.Kind == ValueKind.Class)
                    cls.Base = value.Class;
                else if (value.Kind == ValueKind.Module)
                    cls.BaseName = "M:" + value.Name;
                else if (value.Kind == ValueKind.Global)
                    cls.BaseName = value.Name;
            }
        }
        return self;
    }

    private bool TrySpecialCall(string name, List<LuaValue> arguments, int line, out LuaValue result)
    {
        result = LuaValue.Unknown;
        switch (name)
        {
            case "CreateEntity":
                result = LuaValue.OfEntity(new EntityValue());
                return true;
            case "Prefab":
                RegisterPrefab(arguments, line);
                return true;
            case "require":
                result = Require(arguments);
                return true;
            case "modimport":
                if (TextArg(arguments, 0) is { } imported)
                    _modImports.Add(imported);
                return true;
            case "SpawnPrefab":
                result = TextArg(arguments, 0) is { } spawned
                    ? LuaValue.Including(EntityEvent.Prefab(spawned))
                    : LuaValue.OfEntity(new EntityValue());
                return true;
            case "AddPrefabPostInit":
                if (TextArg(arguments, 0) is { } prefab && FunctionArg(arguments, 1) is { } prefabHook)
                    prefabHook.Bind(0, BindingRank.Declared, LuaValue.Including(EntityEvent.Prefab(prefab)));
                return true;
            case "AddPlayerPostInit":
                FunctionArg(arguments, 0)?.Bind(0, BindingRank.Declared, LuaValue.Including(EntityEvent.Player()));
                return true;
            case "AddPrefabPostInitAny":
                FunctionArg(arguments, 0)?.Bind(0, BindingRank.Declared, LuaValue.OfEntity(new EntityValue()));
                return true;
            case "AddComponentPostInit":
                if (TextArg(arguments, 0) is { } component && FunctionArg(arguments, 1) is { } componentHook)
                {
                    componentHook.Bind(0, BindingRank.Declared, LuaValue.OfComponent(component, new EntityValue()));
                    componentHook.Bind(1, BindingRank.Declared, LuaValue.OfEntity(new EntityValue()));
                }
                return true;
            case "AddClassPostConstruct":
                if (TextArg(arguments, 0) is { } package && FunctionArg(arguments, 1) is { } classHook)
                    classHook.Bind(0, BindingRank.Declared, LuaValue.OfModule(NormalizeModulePath(package)));
                return true;
            default:
                return false;
        }
    }

    private LuaValue Require(List<LuaValue> arguments)
    {
        if (TextArg(arguments, 0) is not { } path)
            return LuaValue.Unknown;
        string module = NormalizeModulePath(path);
        _harvest.Requires.Add(module);
        return LuaValue.OfModule(module);
    }

    private void RegisterPrefab(List<LuaValue> arguments, int line)
    {
        if (FunctionArg(arguments, 1) is not { } constructor)
            return;
        if (TextArg(arguments, 0) is { } name)
        {
            _frame.Function.Prefabs.Add(new PrefabRegistration(name, -1, constructor, line));
            _harvest.PrefabNames.Add(name);
        }
        else if (arguments[0].Kind == ValueKind.Param)
        {
            arguments[0].Function!.Prefabs.Add(new PrefabRegistration(null, arguments[0].ParamIndex, constructor, line));
        }
    }

    private LuaValue ApplyCall(LuaValue callee, List<LuaValue> arguments, int line)
    {
        switch (callee.Kind)
        {
            case ValueKind.Function:
            {
                var fn = callee.Function!;
                for (int i = 0; i < arguments.Count; i++)
                {
                    if (EntityOf(arguments[i]) is { } entity)
                    {
                        entity.Events.Add(EntityEvent.ApplyLocal(fn, i, _frame.ServerSplit));
                        fn.Bind(i, BindingRank.Callback, LuaValue.Including(EntityEvent.Including(entity)));
                    }
                    else if (arguments[i].Kind == ValueKind.Function)
                    {
                        arguments[i].Function!.Bind(0, BindingRank.Factory, LuaValue.Including(EntityEvent.ParamCall("", fn, i)));
                    }
                }
                return fn.Returns.Kind switch
                {
                    ValueKind.Entity => LuaValue.Including(EntityEvent.Including(fn.Returns.Entity!)),
                    ValueKind.Class or ValueKind.Table or ValueKind.Module => fn.Returns,
                    _ => LuaValue.Unknown,
                };
            }
            case ValueKind.Param:
            {
                var owner = callee.Function!;
                foreach (var argument in arguments)
                {
                    if (EntityOf(argument) is { } entity)
                    {
                        owner.ParamCalls.Add((callee.ParamIndex, [.. entity.Events]));
                        break;
                    }
                }
                return LuaValue.Unknown;
            }
            case ValueKind.Global or ValueKind.Module or ValueKind.ModuleMember:
            {
                string key = callee.Kind == ValueKind.Global ? "G:" + Unprefixed(callee.Name) : "M:" + callee.Name;
                bool factory = callee.Kind != ValueKind.Global || IsFactoryName(callee.Name);
                bool hasFunction = false;
                for (int i = 0; i < arguments.Count; i++)
                {
                    if (EntityOf(arguments[i]) is { } entity)
                    {
                        entity.Events.Add(EntityEvent.ApplyRef(key, i, _frame.ServerSplit));
                    }
                    else if (arguments[i].Kind == ValueKind.Function)
                    {
                        hasFunction = true;
                        if (factory)
                            arguments[i]
                                .Function!.Bind(0, BindingRank.Factory, LuaValue.Including(EntityEvent.ParamCall(key, null, i)));
                    }
                }
                if (callee.Kind != ValueKind.Global || hasFunction)
                    _callSites.Add(new CallSite(key, arguments, line));
                return LuaValue.Unknown;
            }
            default:
                return LuaValue.Unknown;
        }
    }

    private LuaValue EvaluateMethodCall(MethodCallExpression call)
    {
        var receiver = Evaluate(call.Receiver);
        var arguments = EvaluateList(call.Arguments);
        HarvestMethodCall(call, arguments);
        if (EntityOf(receiver) is { } entity)
        {
            if (call.Method == "AddComponent" && TextArg(arguments, 0) is { } component)
                entity.Events.Add(EntityEvent.ComponentAdded(component, _modulePath, _frame.ServerSplit));
            BindCallbacks(arguments, entity);
            return LuaValue.Unknown;
        }
        switch (receiver.Kind)
        {
            case ValueKind.EngineObject
                when receiver.Name == "entity"
                    && receiver.Entity is { } owner
                    && call.Method.Length > 3
                    && call.Method.StartsWith("Add", StringComparison.Ordinal):
            {
                string part = call.Method[3..];
                owner.Events.Add(EntityEvent.PartAdded(part, _frame.ServerSplit));
                _harvest.EngineParts.Add(part);
                return LuaValue.Engine(part, owner);
            }
            case ValueKind.Component when receiver.Entity is { } componentOwner:
                BindCallbacks(arguments, componentOwner);
                return LuaValue.Unknown;
            default:
                return LuaValue.Unknown;
        }
    }

    private static void BindCallbacks(List<LuaValue> arguments, EntityValue entity)
    {
        foreach (var argument in arguments)
        {
            if (argument.Kind == ValueKind.Function)
                argument.Function!.Bind(0, BindingRank.Callback, LuaValue.Including(EntityEvent.Including(entity)));
        }
    }

    private void HarvestMethodCall(MethodCallExpression call, List<LuaValue> arguments)
    {
        if (TextArg(arguments, 0) is { } first)
        {
            if (call.Method is "AddTag" or "HasTag" or "RemoveTag")
                _harvest.Tags.Add(first);
            else if (call.Method is "ListenForEvent" or "PushEvent" or "RemoveEventCallback")
                _harvest.Events.Add(first);
        }
        if (call.Receiver is MemberExpression { Name: var objectName } && (objectName == "entity" || IsEngineName(objectName)))
            _harvest.AddEngineCall(objectName, call.Method, call.Arguments.Count);
    }
}
