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

    public static ProgramCode Compile(ScriptProgram program, ScriptSource source) => new Compiler(source).CompileProgram(program);

    private sealed class EnvironmentInfo
    {
        public readonly List<JsValue> Initial = [];
    }

    private enum LocationKind
    {
        Register,
        Environment,
        Global,
    }

    private readonly record struct Location(LocationKind Kind, int Index, int Environment);

    private sealed class FunctionBuilder(FunctionNode? node, FunctionBuilder? parent, bool strict)
    {
        public readonly FunctionNode? Node = node;
        public readonly FunctionBuilder? Parent = parent;
        public readonly bool Strict = strict;
        public readonly Emitter Code = new();
        public readonly List<JsValue> Constants = [];
        public readonly Dictionary<string, int> StringConstants = new(StringComparer.Ordinal);
        public readonly Dictionary<long, int> NumberConstants = [];
        public readonly List<PropertyKey> Keys = [];
        public readonly Dictionary<string, int> KeyIndex = new(StringComparer.Ordinal);
        public readonly List<FunctionTemplate> Functions = [];
        public readonly List<JsValue[]> Environments = [];
        public readonly Dictionary<Binding, Location> Locations = [];
        public readonly List<Control> Controls = [];
        public int RegisterCount;
        public int CompletionRegister = -1;
        public bool NeedsArguments;

        // Where this function keeps `this` and new.target for the arrow functions inside it that capture them.
        public Location? ThisLocation;
        public Location? NewTargetLocation;

        // An optional chain being compiled: where a short-circuit lands, and the depth there.
        public Emitter.Label? ChainEnd;
        public int ChainDepth;

        public bool IsArrow => Node?.IsArrow == true;

        public int NewRegister() => RegisterCount++;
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

    private ProgramCode CompileProgram(ScriptProgram program)
    {
        _f = new FunctionBuilder(null, null, program.Strict);
        _f.CompletionRegister = _f.NewRegister();
        var varNames = new List<string>();
        var lexicalNames = new List<(string, bool)>();
        foreach (Binding binding in program.Scope.Bindings)
        {
            if (binding.IsLexical)
                lexicalNames.Add((binding.Name, binding.Kind == BindingKind.Const));
            else if (binding.Kind != BindingKind.Function)
                varNames.Add(binding.Name);
        }
        var functions = new List<(string, FunctionTemplate)>();
        foreach (FunctionNode function in program.Scope.HoistedFunctions)
            functions.Add((function.Name!.Name, CompileFunction(function, function.Name.Name)));
        foreach (Statement statement in program.Body)
            CompileStatement(statement);
        Code.Emit(OpCode.LoadLocal, 1, _f.CompletionRegister);
        Code.Emit(OpCode.Return, -1);
        FunctionTemplate code = Finish(
            _f,
            "",
            0,
            _source.Text.Length,
            length: 0,
            parameterCount: 0,
            isArrow: false,
            isConstructor: false
        );
        return new ProgramCode
        {
            Code = code,
            VarNames = varNames,
            Functions = functions,
            LexicalNames = lexicalNames,
        };
    }

    private FunctionTemplate Finish(
        FunctionBuilder f,
        string name,
        int start,
        int end,
        int length,
        int parameterCount,
        bool isArrow,
        bool isConstructor
    ) =>
        new()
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
            IsArrow = isArrow,
            IsConstructor = isConstructor,
            NeedsArguments = f.NeedsArguments,
            Code = f.Code.ToCode(),
            Constants = [.. f.Constants],
            Keys = [.. f.Keys],
            Functions = [.. f.Functions],
            Environments = [.. f.Environments],
            PositionPcs = f.Code.PositionPcs,
            PositionOffsets = f.Code.PositionOffsets,
        };

    // Functions.

    private FunctionTemplate CompileFunction(FunctionNode node, string name)
    {
        if (node.IsAsync)
            throw Unsupported("Async functions are not supported yet", node);
        if (
            node.Kind
            is FunctionKind.ClassConstructor
                or FunctionKind.DerivedConstructor
                or FunctionKind.Getter
                or FunctionKind.Setter
        )
            throw Unsupported("Classes, getters and setters are not supported yet", node);

        FunctionBuilder outer = _f;
        int environmentBase = _environments.Count;
        var f = new FunctionBuilder(node, outer, node.Strict);
        _f = f;

        int parameterCount = node.Parameters.Count;
        f.RegisterCount = parameterCount;
        int length = 0;
        while (length < parameterCount && node.Parameters[length] is Identifier)
            length++;

        // The function's environment holds its captured bindings, its own name when captured, and `this` and
        // new.target when an arrow function inside captures them.
        var captured = new List<Binding>();
        foreach (Binding binding in node.Scope.Bindings)
        {
            if (binding.Captured)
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
                f.Locations[binding] = new Location(LocationKind.Environment, Allocate(environment, binding), index);
            if (captureThis)
            {
                f.ThisLocation = new Location(LocationKind.Environment, Allocate(environment, JsValue.Undefined), index);
                f.NewTargetLocation = new Location(LocationKind.Environment, Allocate(environment, JsValue.Undefined), index);
            }
            EmitPushEnvironment(environment);
        }
        if (captureThis)
        {
            Code.Emit(OpCode.LoadThis, 1);
            EmitStore(f.ThisLocation!.Value);
            Code.Emit(OpCode.LoadNewTarget, 1);
            EmitStore(f.NewTargetLocation!.Value);
        }
        for (int i = 0; i < parameterCount; i++)
        {
            if (
                (node.Parameters[i] is AssignmentPattern { Target: Identifier } assigned ? assigned.Target : node.Parameters[i])
                is Identifier { Binding: { Captured: false } parameterBinding }
            )
                f.Locations[parameterBinding] = new Location(LocationKind.Register, i, 0);
        }
        foreach (Binding binding in node.Scope.Bindings)
        {
            if (!f.Locations.ContainsKey(binding))
                f.Locations[binding] = new Location(LocationKind.Register, f.NewRegister(), 0);
        }
        if (selfBinding is not null)
        {
            if (!selfBinding.Captured)
                f.Locations[selfBinding] = new Location(LocationKind.Register, f.NewRegister(), 0);
            Code.Emit(OpCode.LoadCallee, 1);
            EmitStore(f.Locations[selfBinding]);
        }

        // Parameters arrive in registers 0 to n - 1; each moves to its binding's place, with its default.
        for (int i = 0; i < parameterCount; i++)
        {
            Expression parameter = node.Parameters[i];
            Expression? defaultValue = null;
            if (parameter is AssignmentPattern assignment)
            {
                parameter = assignment.Target;
                defaultValue = assignment.Default;
            }
            if (parameter is not Identifier identifier)
                throw Unsupported("Destructuring is not supported yet", parameter);
            Location target = f.Locations[identifier.Binding!];
            // A register parameter is read where it arrives; an earlier duplicate name (sloppy code) is shadowed.
            if (target.Kind == LocationKind.Register && defaultValue is null)
                continue;
            Code.Emit(OpCode.LoadLocal, 1, i);
            if (defaultValue is not null)
            {
                var done = new Emitter.Label();
                Code.Emit(OpCode.Dup, 1);
                Code.Jump(OpCode.JumpIfNotUndefined, -1, done, -1);
                Code.Emit(OpCode.Pop, -1);
                CompileExpression(defaultValue, identifier.Name);
                Code.Mark(done);
            }
            EmitStore(target);
        }
        if (node.Rest is not null)
        {
            if (node.Rest is not Identifier rest)
                throw Unsupported("Destructuring is not supported yet", node.Rest);
            f.NeedsArguments = true;
            Code.Emit(OpCode.CreateRest, 1, parameterCount);
            EmitStore(f.Locations[rest.Binding!]);
        }
        if (node.ArgumentsBinding is { } arguments)
        {
            f.NeedsArguments = true;
            Code.Emit(OpCode.CreateArguments, 1);
            EmitStore(f.Locations[arguments]);
        }
        EmitScopeEntry(node.Scope);

        if (node.ExpressionBody is not null)
        {
            CompileExpression(node.ExpressionBody);
            Code.Emit(OpCode.Return, -1);
        }
        else
        {
            foreach (Statement statement in node.Body!.Body)
                CompileStatement(statement);
            Code.Emit(OpCode.ReturnUndefined, 0);
        }

        while (_environments.Count > environmentBase)
            _environments.RemoveAt(_environments.Count - 1);
        _f = outer;
        bool isConstructor = node.Kind == FunctionKind.Normal && !node.IsAsync;
        return Finish(f, name, node.Start, node.End, length, parameterCount, node.IsArrow, isConstructor);
    }

    // Whether an arrow function inside this one (through other arrows only) reads `this` or new.target.
    private static bool ArrowCapturesThis(Node node)
    {
        foreach (Node? child in node.Children())
        {
            switch (child)
            {
                case null:
                    continue;
                case FunctionNode { IsArrow: true, CapturesThis: true }:
                    return true;
                case FunctionNode:
                    continue;
                default:
                    if (ArrowCapturesThis(child))
                        return true;
                    break;
            }
        }
        return false;
    }

    private void EmitClosure(FunctionNode node, string name)
    {
        FunctionTemplate template = CompileFunction(node, name);
        _f.Functions.Add(template);
        Code.Emit(OpCode.Closure, 1, _f.Functions.Count - 1);
    }

    // Scopes.

    private EnvironmentInfo PushEnvironment()
    {
        var environment = new EnvironmentInfo();
        _environments.Add(environment);
        return environment;
    }

    private static int Allocate(EnvironmentInfo environment, Binding binding) =>
        Allocate(environment, binding.IsLexical ? JsValue.Empty : JsValue.Undefined);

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
            if (!binding.Captured)
            {
                _f.Locations[binding] = new Location(LocationKind.Register, _f.NewRegister(), 0);
                continue;
            }
            if (environment is null)
            {
                environment = PushEnvironment();
                pushed = true;
            }
            _f.Locations[binding] = new Location(
                LocationKind.Environment,
                Allocate(environment, binding),
                _environments.Count - 1
            );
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
            if (binding.IsLexical && _f.Locations[binding].Kind == LocationKind.Register)
            {
                Code.Emit(OpCode.PushEmpty, 1);
                Code.Emit(OpCode.StoreLocal, -1, _f.Locations[binding].Index);
            }
        }
        foreach (FunctionNode function in scope.HoistedFunctions)
        {
            Code.At(function.Start);
            EmitClosure(function, function.Name!.Name);
            EmitStore(LocationOf(function.Name.Binding, function.Name.Name), initialize: true, function.Name.Binding);
        }
    }

    private Location LocationOf(Binding? binding, string name)
    {
        if (binding is null || binding.Scope.Kind == ScopeKind.Program)
            return new Location(LocationKind.Global, KeyIndex(name), 0);
        for (FunctionBuilder? f = _f; f is not null; f = f.Parent)
        {
            if (f.Locations.TryGetValue(binding, out Location location))
            {
                if (location.Kind == LocationKind.Register && f != _f)
                    throw new InvalidOperationException($"'{name}' is captured but kept in a register.");
                return location;
            }
        }
        throw new InvalidOperationException($"No place for the binding '{name}'.");
    }

    // Loads and stores.

    private void EmitLoad(Location location, Binding? binding, string name)
    {
        bool check = binding?.IsLexical == true;
        switch (location.Kind)
        {
            case LocationKind.Register:
                if (check)
                    Code.Emit(OpCode.LoadLocalChecked, 1, location.Index, KeyIndex(name));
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
            default:
                Code.Emit(OpCode.LoadGlobal, 1, location.Index);
                break;
        }
    }

    private void EmitStore(Location location) => EmitStore(location, initialize: true, null);

    // Pops the value into the binding: an initialization skips the dead-zone check; an assignment to a constant throws.
    private void EmitStore(Location location, bool initialize, Binding? binding)
    {
        if (!initialize && binding is not null)
        {
            if (binding.Kind is BindingKind.Const or BindingKind.ClassName)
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
        bool check = !initialize && binding?.IsLexical == true;
        switch (location.Kind)
        {
            case LocationKind.Register:
                if (check)
                    Code.Emit(OpCode.StoreLocalChecked, -1, location.Index, KeyIndex(binding!.Name));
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

    // The text of a callee for "… is not a function", as the source shows it.
    private int CalleeText(Expression callee)
    {
        // V8 shows a parenthesized callee with its parentheses.
        string source = _source.Text;
        int start = callee.Start;
        int end = callee.End;
        int before = start - 1;
        while (before >= 0 && char.IsWhiteSpace(source[before]))
            before--;
        int after = end;
        while (after < source.Length && char.IsWhiteSpace(source[after]))
            after++;
        if (before >= 0 && source[before] == '(' && after < source.Length && source[after] == ')')
        {
            start = before;
            end = after + 1;
        }
        int length = end - start;
        string text = length is > 0 and <= 80 ? source.Substring(start, length) : "expression";
        text = string.Join(' ', text.Split((char[])['\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        return StringConstant(text);
    }
}
