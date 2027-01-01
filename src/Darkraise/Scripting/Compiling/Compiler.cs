using Darkraise.Scripting.Parsing;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Scripting.Compiling;

/// <summary>
/// Compiles a parsed program to bytecode. Bindings no inner function captures live in the frame's registers; captured
/// ones live in environments, one per scope that has any, so a closure keeps exactly what it reads. Program-level
/// bindings are global: properties of the global object, or the shared global lexical environment. It recurses once
/// per tree level, which the parser bounded.
/// </summary>
internal sealed partial class Compiler
{
    private readonly ScriptSource _source;

    // The environments live at the point being compiled, outermost first, across nested functions: a closure made
    // here starts from the top one.
    private readonly List<EnvironmentInfo> _environments = [];

    private FunctionBuilder _f = null!;

    private Compiler(ScriptSource source) => _source = source;

    // With hasValue the code gives the program's completion value, which each statement at its top level keeps.
    public static ProgramCode Compile(ScriptProgram program, ScriptSource source, bool hasValue = false) =>
        new Compiler(source).CompileProgram(program, hasValue);

    public static ModuleCode CompileModule(ScriptProgram program, ScriptSource source) =>
        new Compiler(source).CompileModuleBody(program);

    private sealed class EnvironmentInfo
    {
        public readonly List<JsValue> Initial = [];
    }

    // About what a function's builder and its template take besides their instructions.
    private const int FunctionBytes = 1024;

    private sealed class FunctionBuilder
    {
        // A larger one is let go of rather than kept for other functions.
        private const int MostKept = 4096;

        public readonly Emitter Code = new();
        public readonly List<JsValue> Constants = [];
        public readonly Dictionary<string, int> StringConstants = new(StringComparer.Ordinal);
        public readonly Dictionary<long, int> NumberConstants = [];
        public readonly List<PropertyKey> Keys = [];
        public readonly Dictionary<string, int> KeyIndex = new(StringComparer.Ordinal);
        public readonly List<(int Start, int End)> SourceTexts = [];
        public readonly List<FunctionTemplate> Functions = [];
        public readonly List<TemplateSite> TemplateSites = [];
        public readonly List<EvalSite> EvalSites = [];
        public readonly List<JsValue[]> Environments = [];
        public readonly List<Control> Controls = [];

        // Where lexical bindings in registers enter their dead zone.
        public readonly List<(Binding Binding, int Pc)> DeadZones = [];

        private readonly Stack<int> _freeRegisters = new();

        public FunctionNode? Node { get; private set; }

        public FunctionBuilder? Parent { get; private set; }

        public bool Strict { get; private set; }

        public int RegisterCount;
        public int CompletionRegister;
        public bool NeedsArguments;

        // The parameters that have no value yet at the point being compiled, when a default may read them.
        public HashSet<Binding>? Unbound;

        // Where this function keeps `this`, new.target and, for super(), itself for the arrow functions inside it that
        // capture them.
        public Location? ThisLocation;
        public Location? NewTargetLocation;
        public Location? CalleeLocation;

        // A class constructor's class, for messages.
        public string ClassName = "";

        // For a class's constructor, where its class keeps the function that sets up an instance.
        public Binding? Initializer;

        // An optional chain being compiled: where a short-circuit lands, and the depth there.
        public Emitter.Label? ChainEnd;
        public int ChainDepth;

        public bool IsArrow => Node?.IsArrow == true;

        public bool IsDerived => Node?.Kind == FunctionKind.DerivedConstructor;

        public int NewRegister() => RegisterCount++;

        // A register for a value the compiler keeps for a while, used again once it is released.
        public int TakeRegister() => _freeRegisters.TryPop(out int register) ? register : NewRegister();

        public void ReleaseRegister(int register) => _freeRegisters.Push(register);

        public void Begin(FunctionNode? node, FunctionBuilder? parent, bool strict)
        {
            (Node, Parent, Strict) = (node, parent, strict);
            RegisterCount = 0;
            CompletionRegister = -1;
            NeedsArguments = false;
            Unbound = null;
            ThisLocation = NewTargetLocation = CalleeLocation = null;
            ClassName = "";
            Initializer = null;
            ChainEnd = null;
            ChainDepth = 0;
        }

        // Readies one whose function is finished for another; false when it is better let go of.
        public bool TryClear()
        {
            if (Code.Pc > MostKept || Constants.Count > MostKept || Keys.Count > MostKept)
                return false;
            Code.Clear();
            Constants.Clear();
            StringConstants.Clear();
            NumberConstants.Clear();
            Keys.Clear();
            KeyIndex.Clear();
            SourceTexts.Clear();
            Functions.Clear();
            TemplateSites.Clear();
            EvalSites.Clear();
            Environments.Clear();
            Controls.Clear();
            DeadZones.Clear();
            _freeRegisters.Clear();
            return true;
        }
    }

    // Those of finished functions: a script has thousands, a few at a time.
    private readonly Stack<FunctionBuilder> _idle = new();

    private FunctionBuilder NewBuilder(FunctionNode? node, FunctionBuilder? parent, bool strict)
    {
        if (!_idle.TryPop(out FunctionBuilder? builder))
            builder = new FunctionBuilder();
        builder.Begin(node, parent, strict);
        return builder;
    }

    private abstract class Control(int environmentDepth)
    {
        public int EnvironmentDepth { get; } = environmentDepth;
    }

    private sealed class LoopControl(
        int environmentDepth,
        List<string>? labels,
        Emitter.Label breakLabel,
        Emitter.Label continueLabel,
        int continueDepth
    ) : Control(environmentDepth)
    {
        public List<string>? Labels { get; } = labels;
        public Emitter.Label BreakLabel { get; } = breakLabel;
        public Emitter.Label ContinueLabel { get; } = continueLabel;
        public int ContinueDepth { get; } = continueDepth;
    }

    // A labelled statement or a switch: break only.
    private sealed class BlockControl(int environmentDepth, List<string>? labels, Emitter.Label breakLabel, bool isSwitch)
        : Control(environmentDepth)
    {
        public List<string>? Labels { get; } = labels;
        public Emitter.Label BreakLabel { get; } = breakLabel;
        public bool IsSwitch { get; } = isSwitch;
    }

    private sealed class TryCatchControl(int environmentDepth) : Control(environmentDepth);

    private sealed class TryFinallyControl(int environmentDepth, Emitter.Label finallyLabel) : Control(environmentDepth)
    {
        public Emitter.Label FinallyLabel { get; } = finallyLabel;
    }

    // Inside a finally block: its return address is on the stack.
    private sealed class FinallyBodyControl(int environmentDepth) : Control(environmentDepth);

    private Emitter Code => _f.Code;

    // The program.

    private ProgramCode CompileProgram(ScriptProgram program, bool hasValue)
    {
        _f = NewBuilder(null, null, program.Strict);
        if (hasValue)
            _f.CompletionRegister = _f.NewRegister();
        var blockNames = new List<string>();
        var varNames = new List<string>();
        var lexicalNames = new List<(string, bool)>();
        foreach (Binding binding in program.Scope.Bindings)
        {
            if (binding.IsLexical)
                lexicalNames.Add((binding.Name, binding.Kind == BindingKind.Const));
            else if (binding.IsFromBlock)
                blockNames.Add(binding.Name);
            else if (binding.Kind != BindingKind.Function)
                varNames.Add(binding.Name);
        }
        var functions = new List<(string, FunctionTemplate)>();
        foreach (FunctionNode function in program.Scope.HoistedFunctions)
            functions.Add((function.Name!.Name, CompileFunction(function, function.Name.Name)));
        foreach (Statement statement in program.Body)
            CompileStatement(statement);
        if (hasValue)
        {
            Code.Emit(OpCode.LoadLocal, 1, _f.CompletionRegister);
            Code.Emit(OpCode.Return, -1);
        }
        else
            Code.Emit(OpCode.ReturnUndefined, 0);
        FunctionTemplate code = Finish(
            _f,
            "",
            0,
            _source.Text.Length,
            length: 0,
            parameterCount: 0,
            FunctionKind.Normal,
            isConstructor: false
        );
        return new ProgramCode
        {
            Code = code,
            VarNames = varNames,
            BlockNames = blockNames,
            Functions = functions,
            LexicalNames = lexicalNames,
        };
    }

    // The module's function has one environment, for all the bindings that outlive its frame.
    private ModuleCode CompileModuleBody(ScriptProgram program)
    {
        FunctionNode node = ((FunctionExpression)((ExpressionStatement)program.Body[0]).Expression).Function;
        FunctionTemplate body = CompileFunction(node, "");
        return new ModuleCode
        {
            Body = body,
            Syntax = program.Module!,
            ExportSlots = [.. program.Module!.LocalExports.Select(export => export.Local.Location.Index)],
        };
    }

    private FunctionTemplate Finish(
        FunctionBuilder f,
        string name,
        int start,
        int end,
        int length,
        int parameterCount,
        FunctionKind kind,
        bool isConstructor,
        FunctionNode? node = null
    )
    {
        foreach ((Binding binding, int pc) in f.DeadZones)
        {
            if (!binding.IsChecked)
                f.Code.Skip(pc, OpCode.PushEmpty, OpCode.StoreLocal);
        }
        var template = new FunctionTemplate
        {
            Name = name,
            Source = _source,
            SourceStart = start,
            SourceEnd = end,
            Length = length,
            ParameterCount = parameterCount,
            RegisterCount = f.RegisterCount,
            MaxStack = f.Code.MaxDepth + 1,
            Strict = f.Strict,
            IsArrow = kind == FunctionKind.Arrow,
            IsAsync = node?.IsAsync == true,
            IsGenerator = node?.IsGenerator == true,
            IsModule = node?.IsModule == true,
            IsConstructor = isConstructor,
            IsClassConstructor = kind is FunctionKind.ClassConstructor or FunctionKind.DerivedConstructor,
            IsDerivedConstructor = kind == FunctionKind.DerivedConstructor,
            NeedsArguments = f.NeedsArguments,
            HasCallee = !f.Strict && node?.HasSimpleParameters != false,
            Code = f.Code.ToCode(),
            Constants = [.. f.Constants],
            Keys = [.. f.Keys],
            SourceTexts = [.. f.SourceTexts],
            Functions = [.. f.Functions],
            TemplateSites = [.. f.TemplateSites],
            EvalSites = [.. f.EvalSites],
            Environments = [.. f.Environments],
            PositionPcs = f.Code.PositionPcs,
            PositionOffsets = f.Code.PositionOffsets,
        };
        _source.Kept.Bytes += template.KeptBytes;
        if (f.TryClear())
            _idle.Push(f);
        return template;
    }

    // Functions.

    // A class's constructor has the whole class as its text.
    private FunctionTemplate CompileFunction(FunctionNode node, string name, ClassNode? @class = null)
    {
        Heap.Allocate(FunctionBytes);
        FunctionBuilder outer = _f;
        int environmentBase = _environments.Count;
        FunctionBuilder f = NewBuilder(node, outer, node.Strict);
        f.ClassName = @class is null ? "" : name;
        f.Initializer = @class?.InitializerBinding;
        _f = f;

        int parameterCount = node.Parameters.Count;
        f.RegisterCount = parameterCount;
        if (node.IsEval)
            f.CompletionRegister = f.NewRegister();
        int length = 0;
        while (length < parameterCount && node.Parameters[length] is not AssignmentPattern)
            length++;

        // The function's environment holds its captured bindings, its own name when captured, and `this`, new.target
        // and, for a derived constructor's super(), the function, when an arrow function inside captures them.
        var captured = new List<Binding>();
        foreach (Binding binding in node.Scope.Bindings)
        {
            if (binding.Kind == BindingKind.Import)
                binding.Location = new Location(LocationKind.Import, binding.ImportIndex, 0);
            else if (binding.Captured)
                captured.Add(binding);
        }
        Binding? selfBinding = node.NameScope?.Find(node.Name!.Name);
        if (selfBinding is { Captured: true })
            captured.Add(selfBinding);
        bool captureThis = !node.IsArrow && node.UsesThis && ArrowCapturesThis(node);
        if (captured.Count > 0 || captureThis)
        {
            EnvironmentInfo environment = PushEnvironment();
            int index = _environments.Count - 1;
            foreach (Binding binding in captured)
                binding.Location = new Location(LocationKind.Environment, Allocate(environment, binding), index);
            if (captureThis)
            {
                Location Place() => new(LocationKind.Environment, Allocate(environment, JsValue.Undefined), index);
                f.ThisLocation = f.IsDerived
                    ? new Location(LocationKind.Environment, Allocate(environment, JsValue.Empty), index)
                    : Place();
                f.NewTargetLocation = Place();
                if (f.IsDerived)
                    f.CalleeLocation = Place();
            }
            EmitPushEnvironment(environment);
        }
        if (captureThis)
        {
            // A derived constructor's `this` is bound by super().
            if (f.CalleeLocation is { } callee)
            {
                Code.Emit(OpCode.LoadCallee, 1);
                EmitStore(callee);
            }
            else
            {
                Code.Emit(OpCode.LoadThis, 1);
                EmitStore(f.ThisLocation!.Value);
            }
            Code.Emit(OpCode.LoadNewTarget, 1);
            EmitStore(f.NewTargetLocation!.Value);
        }
        // A base class's instance is complete before its constructor's parameters are read; a derived one's, after super().
        if (f.Initializer is not null && !f.IsDerived)
        {
            Code.Emit(OpCode.LoadThis, 1);
            EmitInstanceInitializer(f);
            Code.Emit(OpCode.Pop, -1);
        }
        for (int i = 0; i < parameterCount; i++)
        {
            if (
                (node.Parameters[i] is AssignmentPattern { Target: Identifier } assigned ? assigned.Target : node.Parameters[i])
                is Identifier { Binding: { Captured: false } parameterBinding }
            )
                parameterBinding.Location = new Location(LocationKind.Register, i, 0);
        }
        foreach (Binding binding in node.Scope.Bindings)
        {
            if (binding.Location.Kind == LocationKind.None)
                binding.Location = new Location(LocationKind.Register, f.NewRegister(), 0);
        }
        if (selfBinding is not null)
        {
            if (!selfBinding.Captured)
                selfBinding.Location = new Location(LocationKind.Register, f.NewRegister(), 0);
            Code.Emit(OpCode.LoadCallee, 1);
            EmitStore(selfBinding.Location);
        }

        if (node.ArgumentsBinding is { } arguments)
        {
            f.NeedsArguments = true;
            Code.Emit(OpCode.CreateArguments, 1);
            EmitStore(arguments.Location);
        }

        // Parameters arrive in registers 0 to n - 1; each moves to its binding's place, with its default.
        if (node.HasParameterExpressions)
            f.Unbound = [.. node.Scope.Bindings.Where(binding => binding.StartsUnbound)];
        for (int i = 0; i < parameterCount; i++)
        {
            Expression parameter = node.Parameters[i];
            Expression? defaultValue = null;
            if (parameter is AssignmentPattern assignment)
            {
                parameter = assignment.Target;
                defaultValue = assignment.Default;
            }
            var identifier = parameter as Identifier;
            // A register parameter is read where it arrives; an earlier duplicate name (sloppy code) is shadowed.
            if (identifier is not null && defaultValue is null && identifier.Binding!.Location.Kind == LocationKind.Register)
            {
                f.Unbound?.Remove(identifier.Binding!);
                continue;
            }
            Code.Emit(OpCode.LoadLocal, 1, i);
            if (defaultValue is not null)
                CompileDefault(defaultValue, identifier?.Name);
            CompileBinding(parameter, initialize: true);
        }
        if (node.Rest is not null)
        {
            f.NeedsArguments = true;
            Code.Emit(OpCode.CreateRest, 1, parameterCount);
            CompileBinding(node.Rest, initialize: true);
        }
        if (node.MapsArguments)
            MapArguments(node);
        if (node.EvalVariables is not null)
            EmitEvalVariables(node);
        EmitScopeEntry(node.Scope);
        if (node.BodyScope is { } body)
        {
            EnterScope(body);
            // A var of a parameter's name starts with the parameter's value.
            foreach (Binding binding in body.Bindings)
            {
                if (binding.Kind == BindingKind.Var && node.Scope.Find(binding.Name) is { } parameter)
                {
                    EmitLoad(parameter.Location, parameter, parameter.Name);
                    EmitStore(binding.Location);
                }
            }
        }

        // A generator's call ends here, its parameters bound, and a module's, its functions made.
        if (node.IsGenerator || node.IsModule)
            Code.Emit(OpCode.InitialYield, 0);
        if (node.ExpressionBody is not null)
        {
            CompileExpression(node.ExpressionBody);
            Code.Emit(OpCode.Return, -1);
        }
        else
        {
            foreach (Statement statement in node.Body!.Body)
                CompileStatement(statement);
            if (f.IsDerived)
            {
                Code.Emit(OpCode.PushUndefined, 1);
                EmitReturn(_environments.Count);
            }
            else if (node.IsEval)
            {
                Code.Emit(OpCode.LoadLocal, 1, f.CompletionRegister);
                Code.Emit(OpCode.Return, -1);
            }
            else
                Code.Emit(OpCode.ReturnUndefined, 0);
        }

        while (_environments.Count > environmentBase)
            _environments.RemoveAt(_environments.Count - 1);
        _f = outer;
        bool isConstructor =
            !node.IsAsync
            && !node.IsGenerator
            && !node.IsModule
            && node.Kind is FunctionKind.Normal or FunctionKind.ClassConstructor or FunctionKind.DerivedConstructor;
        Node text = @class is null ? node : @class;
        return Finish(f, name, text.Start, text.End, length, parameterCount, node.Kind, isConstructor, node);
    }

    // The last parameter of a name is the variable; those before it are only values.
    private void MapArguments(FunctionNode node)
    {
        Binding arguments = node.ArgumentsBinding!;
        var seen = new HashSet<Binding>(ReferenceEqualityComparer.Instance);
        for (int i = node.Parameters.Count - 1; i >= 0; i--)
        {
            if (node.Parameters[i] is not Identifier { Binding: { } parameter } || !seen.Add(parameter))
                continue;
            Location place = parameter.Location;
            if (place.Kind != LocationKind.Environment || ReferenceEquals(parameter, arguments))
                continue;
            EmitLoad(arguments.Location, arguments, arguments.Name);
            Code.Emit(OpCode.MapArgument, -1, i, _environments.Count - 1 - place.Environment, place.Index);
        }
    }

    // Whether an arrow function inside this one (through other arrows only) reads `this` or new.target.
    private static bool ArrowCapturesThis(Node node)
    {
        var arrows = new CapturingArrows();
        node.ShowChildren(arrows);
        return arrows.IsFound;
    }

    private sealed class CapturingArrows : NodeVisitor
    {
        internal bool IsFound { get; private set; }

        public override void Take(Node? child)
        {
            if (IsFound || child is null)
                return;
            if (child is FunctionNode function)
                IsFound = function is { IsArrow: true, CapturesThis: true };
            else if (child is CallExpression { Eval: not null })
                IsFound = true;
            else
                child.ShowChildren(this);
        }
    }

    // A method that no DefineMember gives its home object takes the one `homeDepth` below the top.
    private void EmitClosure(FunctionNode node, string name, int homeDepth = -1)
    {
        FunctionTemplate template = CompileFunction(node, name);
        _f.Functions.Add(template);
        if (homeDepth < 0)
            Code.Emit(OpCode.Closure, 1, _f.Functions.Count - 1);
        else
            Code.Emit(OpCode.MethodClosure, 1, _f.Functions.Count - 1, homeDepth);
    }

    // Scopes.

    private EnvironmentInfo PushEnvironment()
    {
        var environment = new EnvironmentInfo();
        _environments.Add(environment);
        return environment;
    }

    private static int Allocate(EnvironmentInfo environment, Binding binding) =>
        Allocate(environment, binding.IsLexical || binding.StartsUnbound ? JsValue.Empty : JsValue.Undefined);

    private static int Allocate(EnvironmentInfo environment, JsValue initial)
    {
        environment.Initial.Add(initial);
        return environment.Initial.Count - 1;
    }

    private void EmitPushEnvironment(EnvironmentInfo environment)
    {
        _f.Environments.Add([.. environment.Initial]);
        Code.Emit(OpCode.PushEnv, 0, _f.Environments.Count - 1);
    }

    // Enters a block-level scope: an environment for its captured bindings, registers for the rest, the temporal dead
    // zone for its lexical ones, and its function declarations. Returns whether it pushed an environment.
    private bool EnterScope(Scope? scope)
    {
        if (scope is null)
            return false;
        bool pushed = false;
        EnvironmentInfo? environment = null;
        foreach (Binding binding in scope.Bindings)
        {
            binding.IsDeclared = false;
            if (!binding.Captured)
            {
                binding.Location = new Location(LocationKind.Register, _f.NewRegister(), 0);
                continue;
            }
            if (environment is null)
            {
                environment = PushEnvironment();
                pushed = true;
            }
            binding.Location = new Location(LocationKind.Environment, Allocate(environment, binding), _environments.Count - 1);
        }
        if (environment is not null)
            EmitPushEnvironment(environment);
        EmitScopeEntry(scope);
        return pushed;
    }

    private void ExitScope(bool pushed)
    {
        if (!pushed)
            return;
        Code.Emit(OpCode.PopEnv, 0);
        _environments.RemoveAt(_environments.Count - 1);
    }

    // The temporal dead zone of lexical bindings in registers, then the scope's function declarations.
    private void EmitScopeEntry(Scope scope)
    {
        foreach (Binding binding in scope.Bindings)
        {
            if (binding.IsLexical && binding.Location.Kind == LocationKind.Register)
            {
                _f.DeadZones.Add((binding, Code.Pc));
                Code.Emit(OpCode.PushEmpty, 1);
                Code.Emit(OpCode.StoreLocal, -1, binding.Location.Index);
            }
        }
        if (scope.Function is { EvalVariables: not null } && scope.Function.Scope == scope)
            return;
        foreach (FunctionNode function in scope.HoistedFunctions)
        {
            Code.At(function.Start);
            EmitClosure(function, function.Name!.Name == ModuleSyntax.DefaultBinding ? "default" : function.Name.Name);
            EmitStore(LocationOf(function.Name.Binding, function.Name.Name), initialize: true, function.Name.Binding);
        }
    }

    private Location LocationOf(Binding? binding, string name)
    {
        if (binding is { Place: { } place })
            return LocationAt(place);
        if (binding is null || binding.Scope.Kind == ScopeKind.Program)
            return new Location(LocationKind.Global, KeyIndex(name), 0);
        if (binding.Location.Kind != LocationKind.None)
            return binding.Location;
        throw new InvalidOperationException($"No place for the binding '{name}'.");
    }

    // Loads and stores.

    private void EmitLoad(Location location, Binding? binding, string name)
    {
        bool check = IsChecked(location, binding);
        switch (location.Kind)
        {
            case LocationKind.Register:
                if (check)
                    Code.Emit(OpCode.LoadLocalChecked, 1, RegisterOf(location, binding!), KeyIndex(name));
                else
                    Code.Emit(OpCode.LoadLocal, 1, location.Index);
                break;
            case LocationKind.Environment:
                int hops = _environments.Count - 1 - location.Environment;
                if (check)
                    Code.Emit(OpCode.LoadEnvChecked, 1, hops, location.Index, KeyIndex(name));
                else
                    Code.Emit(OpCode.LoadEnv, 1, hops, location.Index);
                break;
            case LocationKind.Import:
                Code.Emit(OpCode.LoadImport, 1, location.Index, KeyIndex(name));
                break;
            default:
                Code.Emit(OpCode.LoadGlobal, 1, location.Index);
                break;
        }
    }

    // Whether reading or assigning the binding may find it in its dead zone. A parameter in a register is read by its own
    // function alone, in source order, so the compiler knows; one in an environment is checked at each read.
    private bool IsChecked(Location location, Binding? binding)
    {
        if (binding is null)
            return false;
        if (!binding.IsLexical)
            return binding.StartsUnbound && (location.Kind == LocationKind.Environment || _f.Unbound?.Contains(binding) == true);
        if (binding.IsDeclared)
            return false;
        binding.IsChecked = true;
        return true;
    }

    // An unbound parameter's register holds the argument, so an empty one stands in for it.
    private int RegisterOf(Location location, Binding binding)
    {
        if (_f.Unbound?.Contains(binding) != true)
            return location.Index;
        int empty = _f.TakeRegister();
        Code.Emit(OpCode.PushEmpty, 1);
        Code.Emit(OpCode.StoreLocal, -1, empty);
        _f.ReleaseRegister(empty);
        return empty;
    }

    private void EmitStore(Location location) => EmitStore(location, initialize: true, null);

    // Pops the value into the binding: an initialization skips the dead-zone check; an assignment to a constant throws.
    private void EmitStore(Location location, bool initialize, Binding? binding)
    {
        if (!initialize && binding is not null)
        {
            if (binding.Kind is BindingKind.Const or BindingKind.ClassName or BindingKind.Import)
            {
                // A constant still in its dead zone throws a ReferenceError first.
                EmitLoad(location, binding, binding.Name);
                Code.Emit(OpCode.Pop, -1);
                Code.Emit(OpCode.ThrowConstAssign, 0, KeyIndex(binding.Name));
                Code.Emit(OpCode.Pop, -1);
                return;
            }
            if (binding.Kind == BindingKind.FunctionName)
            {
                if (_f.Strict)
                    Code.Emit(OpCode.ThrowConstAssign, 0, KeyIndex(binding.Name));
                Code.Emit(OpCode.Pop, -1);
                return;
            }
        }
        bool check = !initialize && IsChecked(location, binding);
        if (initialize && binding is not null)
        {
            _f.Unbound?.Remove(binding);
            if (binding.IsLexical && !binding.Scope.IsSwitch)
                binding.IsDeclared = true;
        }
        switch (location.Kind)
        {
            case LocationKind.Register:
                if (check)
                    Code.Emit(OpCode.StoreLocalChecked, -1, RegisterOf(location, binding!), KeyIndex(binding!.Name));
                else
                    Code.Emit(OpCode.StoreLocal, -1, location.Index);
                break;
            case LocationKind.Environment:
                int hops = _environments.Count - 1 - location.Environment;
                if (check)
                    Code.Emit(OpCode.StoreEnvChecked, -1, hops, location.Index, KeyIndex(binding!.Name));
                else
                    Code.Emit(OpCode.StoreEnv, -1, hops, location.Index);
                break;
            default:
                if (initialize && binding?.IsLexical == true)
                    Code.Emit(OpCode.InitGlobalLexical, -1, location.Index);
                else
                    Code.Emit(OpCode.StoreGlobal, -1, location.Index);
                break;
        }
    }

    // Constants and keys.

    private int KeyIndex(string name)
    {
        if (_f.KeyIndex.TryGetValue(name, out int index))
            return index;
        _f.Keys.Add(name);
        _f.KeyIndex[name] = _f.Keys.Count - 1;
        return _f.Keys.Count - 1;
    }

    private int StringConstant(string value)
    {
        if (_f.StringConstants.TryGetValue(value, out int index))
            return index;
        _f.Constants.Add(value);
        _f.StringConstants[value] = _f.Constants.Count - 1;
        return _f.Constants.Count - 1;
    }

    private int NumberConstant(double value)
    {
        long bits = BitConverter.DoubleToInt64Bits(value);
        if (_f.NumberConstants.TryGetValue(bits, out int index))
            return index;
        _f.Constants.Add(value);
        _f.NumberConstants[bits] = _f.Constants.Count - 1;
        return _f.Constants.Count - 1;
    }

    private void EmitString(string value) => Code.Emit(OpCode.PushConst, 1, StringConstant(value));

    private void EmitNumber(double value)
    {
        if (value is >= int.MinValue and <= int.MaxValue && value == (int)value && !(value == 0 && double.IsNegative(value)))
            Code.Emit(OpCode.PushInt, 1, (int)value);
        else
            Code.Emit(OpCode.PushConst, 1, NumberConstant(value));
    }

    private static ScriptSyntaxException Unsupported(string message, Node node) =>
        new(ScriptErrorKind.Syntax, message, node.Line, node.Column);

    // Where V8 reports an error of an expression's value: a member at its property.
    private static int SourceOffset(Expression expression) =>
        expression is MemberExpression member ? NameOffset(member) : expression.Start;

    private const int MaxSourceText = 80;

    private const string IntermediateValue = "(intermediate value)";

    // The text of an expression for messages such as "… is not a function", as V8 prints it: a chain of members and
    // calls without the calls' arguments, and what the chain starts from as the source shows it. Of a longer one, the end.
    private int SourceText(Expression expression)
    {
        (int Start, int End)? written =
            IsAsWritten(expression) ? (expression.Start, expression.End)
            : expression is ChainExpression or CallExpression or MemberExpression ? null
            : OwnPlace(expression);
        if (written is { } place && !HasBreaks(place))
        {
            _f.SourceTexts.Add(place);
            return FunctionTemplate.FirstSourceText - (_f.SourceTexts.Count - 1);
        }
        // From the last member back.
        List<string> parts = [];
        int length = 0;
        void Add(string part)
        {
            parts.Add(part);
            length += part.Length;
        }
        Expression? at = expression;
        while (at is not null && length <= MaxSourceText)
        {
            switch (at)
            {
                case ChainExpression chain:
                    at = chain.Expression;
                    break;
                case CallExpression call:
                    Add("(...)");
                    at = call.Callee;
                    break;
                case MemberExpression member:
                    Add(
                        (member.Name ?? (member.Property as StringLiteral)?.Value) is { } name
                            ? (member.Optional ? "?." : ".") + name
                            : $"[{OwnText(member.Property!)}]"
                    );
                    at = member.Object;
                    break;
                default:
                    Add(OwnText(at));
                    at = null;
                    break;
            }
        }
        parts.Reverse();
        string text = string.Concat(parts);
        if (text.Length > MaxSourceText)
        {
            int cut = text.IndexOf('.', text.Length - MaxSourceText);
            text = "…" + text[(cut < 0 ? text.Length - MaxSourceText : cut)..];
        }
        return StringConstant(text);
    }

    // Whether the text is what the source has there, as for `a.b.c`: nothing is between the names, and no escape is in them.
    private static bool IsAsWritten(Expression expression)
    {
        int length = 0;
        Expression at = expression;
        while (at is MemberExpression { Name: { } name, PrivateName: null } member)
        {
            length += name.Length + (member.Optional ? 2 : 1);
            at = member.Object;
        }
        length += at switch
        {
            Identifier identifier => identifier.Name.Length,
            ThisExpression => "this".Length,
            _ => MaxSourceText,
        };
        return length < MaxSourceText && length == expression.End - expression.Start;
    }

    private string OwnText(Expression expression)
    {
        if (OwnPlace(expression) is not { } place)
            return IntermediateValue;
        string text = _source.Text[place.Start..place.End];
        return HasBreaks(place) ? string.Join(' ', text.Split(Breaks, StringSplitOptions.RemoveEmptyEntries)).Trim() : text;
    }

    private static readonly char[] Breaks = ['\n', '\r', '\t'];

    private bool HasBreaks((int Start, int End) place) =>
        _source.Text.AsSpan(place.Start, place.End - place.Start).IndexOfAny('\n', '\r', '\t') >= 0;

    // Where the source has the expression, when a message can show it as it stands there.
    private (int Start, int End)? OwnPlace(Expression expression)
    {
        if (expression is FunctionExpression or ClassExpression or NewExpression or SuperExpression)
            return null;
        string source = _source.Text;
        int start = expression.Start;
        int end = expression.End;
        // V8 shows an operator's result with its parentheses.
        if (expression is not (Identifier or ThisExpression))
        {
            int before = start - 1;
            while (before >= 0 && char.IsWhiteSpace(source[before]))
                before--;
            int after = end;
            while (after < source.Length && char.IsWhiteSpace(source[after]))
                after++;
            if (before >= 0 && source[before] == '(' && after < source.Length && source[after] == ')')
                (start, end) = (before, after + 1);
        }
        return end - start > MaxSourceText ? null : (start, end);
    }
}
