using Darkraise.Scripting.Compiling;
using Darkraise.Scripting.Parsing;

namespace Darkraise.Scripting.Runtime;

/// <summary>Says what refuses a text that is to become code, or null.</summary>
/// <param name="text">The text.</param>
/// <param name="isFunction">Whether it is the whole text of a function that a constructor makes.</param>
internal delegate JsException? TextCodeRule(string text, bool isFunction);

// Code that scripts make from text: eval, and the constructors of functions. It runs within the task that made it.
internal sealed partial class Realm
{
    // Asked before each text becomes code, for what refuses it. Null refuses every text, and there is no `eval`.
    public TextCodeRule? CodeFromText { get; }

    public TextCodeRule? CodeFromTrustedText { get; init; }

    // The origin of code that a built-in function makes while no script runs, as when a timer calls eval.
    public object? OriginOfUnasked { get; init; }

    // The one function whose calls by its name are direct evals.
    public NativeFunction? Eval { get; private set; }

    private void AddEval()
    {
        if (CodeFromText is null)
            return;
        Eval = Method(
            GlobalObject,
            "eval",
            1,
            static (realm, _, arguments) =>
            {
                JsValue text = Argument(arguments, 0);
                return IsCode(text) ? realm.Interpreter.Call(realm.CompileEval(text, null, null), JsValue.Undefined, []) : text;
            }
        );
    }

    // Whether eval runs a value; it gives any other back.
    public static bool IsCode(in JsValue value) => value.IsString || value.ObjectOrNull is JsTrustedCode;

    private NativeFunction FunctionConstructor(string name, bool isAsync, bool isGenerator) =>
        new(
            this,
            name,
            1,
            (realm, _, arguments) => realm.MakeFunction(arguments, null, isAsync, isGenerator),
            (realm, arguments, newTarget) => realm.MakeFunction(arguments, newTarget, isAsync, isGenerator)
        );

    // CreateDynamicFunction.
    private JsValue MakeFunction(ReadOnlySpan<JsValue> arguments, JsObject? newTarget, bool isAsync, bool isGenerator)
    {
        if (CodeFromText is null)
            throw JsException.Type("Code generation from strings disallowed for this context");
        JsValue text = $"{(isAsync ? "async " : "")}function{(isGenerator ? "*" : "")} anonymous(";
        for (int i = 0; i < arguments.Length - 1; i++)
        {
            if (i > 0)
                text = Operations.Concat(text, ",");
            text = Operations.Concat(text, Operations.ToStringValue(this, arguments[i]));
        }
        text = Operations.Concat(text, "\n");
        int parametersEnd = text.StringLength;
        text = Operations.Concat(text, ") {\n");
        if (arguments.Length > 0)
            text = Operations.Concat(text, Operations.ToStringValue(this, arguments[^1]));
        text = Operations.Concat(text, "\n}");

        FunctionTemplate template = Compile(
            text,
            directIn: null,
            (written, source) =>
                Compiler.Compile(Parser.ParseFunctionText(written, parametersEnd, isAsync, Limits), source).Code.Functions[0],
            isFunction: true
        );
        var function = new ScriptFunction(this, template, null);
        if (newTarget is not null)
            function.SetPrototype(PrototypeFor(newTarget, function.Prototype!));
        return function.AsValue();
    }

    // An eval's text as a function to call at once, with its variables in the global scope declared: of a direct eval at `site` in
    // `environment`, or of an indirect one.
    public ScriptFunction CompileEval(in JsValue text, EvalSite? site, Environment? environment)
    {
        EvalCode code = Compile(
            text,
            directIn: site is null ? null : Interpreter.CurrentPosition.Source,
            (written, source) =>
                Compiler.CompileEval(
                    Parser.ParseEval(written, site?.Syntax ?? EvalSyntax.Global, site?.Scope, Limits),
                    source,
                    site
                )
        );
        DeclareEval(code);
        return new ScriptFunction(this, code.Code, environment);
    }

    // Code of a direct eval has what is of the script around it besides the names: a handler attribute's scope and a module's
    // imports.
    private T Compile<T>(in JsValue text, ScriptSource? directIn, Func<string, ScriptSource, T> compile, bool isFunction = false)
    {
        var trusted = text.ObjectOrNull as JsTrustedCode;
        if ((trusted?.Text.Length ?? text.StringLength) > Limits.MaxSourceLength)
            throw JsException.Range($"The script is longer than {Limits.MaxSourceLength} characters");
        string written = trusted?.Text ?? text.AsStringUnchecked;
        if ((trusted is null ? CodeFromText! : CodeFromTrustedText!)(written, isFunction) is { } refusal)
            throw refusal;
        // Reading it can end within its first token, and all of it is walked over to place an error.
        Heap.Step(written.Length >> 7);
        SourcePosition at = Interpreter.CurrentPosition;
        var source = new ScriptSource(written)
        {
            Origin = Interpreter.CurrentOrigin ?? (at.IsKnown ? null : OriginOfUnasked),
            ModuleAddress = at.Source?.ModuleAddress,
            Scope = directIn?.Scope,
            Imports = directIn?.Imports,
            IsMade = true,
            MadeAt = at.Source?.Locate(at.Offset),
        };
        try
        {
            return Interpreter.Hiding(() => DeepCode.Read(() => compile(written, source)));
        }
        catch (ScriptSyntaxException e)
        {
            JsException exception =
                e.Kind == ScriptErrorKind.Limit ? JsException.Range(e.Message) : JsException.Syntax(e.Message);
            exception.Position = new SourcePosition(source, source.OffsetOf(e.Line, e.Column));
            throw exception;
        }
    }

    // EvalDeclarationInstantiation in the global scope: all is checked before anything is declared.
    private void DeclareEval(EvalCode code)
    {
        foreach (string name in code.VarNames.Concat(code.FunctionNames))
        {
            if (_lexicals.ContainsKey(name))
                throw JsException.Syntax($"Identifier '{name}' has already been declared");
        }
        foreach (string name in code.FunctionNames)
        {
            if (!CanDeclareGlobalFunction(name))
                throw JsException.Type($"Identifier '{name}' has already been declared");
        }
        foreach (string name in code.VarNames)
        {
            if (!GlobalObject.HasOwnProperty(name) && !GlobalObject.IsExtensibleNow())
                throw JsException.Type($"Identifier '{name}' has already been declared");
        }
        foreach (string name in code.VarNames.Concat(code.BlockNames.Where(name => !_lexicals.ContainsKey(name))))
        {
            if (!GlobalObject.HasOwnProperty(name))
                GlobalObject.DefineOwnProperty(name, PropertyDescriptor.Data(JsValue.Undefined, PropertyFlags.Default));
        }
    }

    private bool CanDeclareGlobalFunction(string name) =>
        !GlobalObject.TryGetOwnProperty(name, out PropertyDescriptor existing)
            ? GlobalObject.IsExtensibleNow()
            : existing.Configurable || !existing.IsAccessor && existing.Writable && existing.Enumerable;

    public void DeclareGlobalFunction(string name, JsValue function, bool isDeletable)
    {
        if (!GlobalObject.TryGetOwnProperty(name, out PropertyDescriptor existing) || existing.Configurable)
        {
            PropertyFlags flags = PropertyFlags.Writable | PropertyFlags.Enumerable;
            GlobalObject.DefineOwnProperty(
                name,
                PropertyDescriptor.Data(function, isDeletable ? flags | PropertyFlags.Configurable : flags)
            );
        }
        else
            GlobalObject.Set(name, function, GlobalThis.AsValue());
    }

    // A variable that a direct eval makes in the function around it: a property of an object that no script sees.
    public static void DeclareVariable(ref JsValue names, in PropertyKey name, in JsValue value)
    {
        if (names.ObjectOrNull is not { } variables)
            names = (variables = new JsObject(null)).AsValue();
        if (!value.IsEmpty)
            variables.Set(name, value, names);
        else if (!variables.HasOwnProperty(name))
            variables.Set(name, JsValue.Undefined, names);
    }
}
