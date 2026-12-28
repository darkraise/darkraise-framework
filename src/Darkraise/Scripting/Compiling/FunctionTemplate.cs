using Darkraise.Scripting.Runtime;

namespace Darkraise.Scripting.Compiling;

/// <summary>The compiled code of a function or a program, shared by every closure made from it.</summary>
internal sealed class FunctionTemplate
{
    public required string Name { get; init; }

    public required ScriptSource Source { get; init; }

    // The function's own text, for Function.prototype.toString.
    public int SourceStart { get; init; }

    public int SourceEnd { get; init; }

    // The parameters before the first default or rest.
    public int Length { get; init; }

    // Registers 0 to ParameterCount - 1 receive the arguments.
    public int ParameterCount { get; init; }

    public int RegisterCount { get; init; }

    public int MaxStack { get; init; }

    public bool Strict { get; init; }

    public bool IsArrow { get; init; }

    // Calls return a promise; the body runs until its first await.
    public bool IsAsync { get; init; }

    public bool IsConstructor { get; init; }

    // A class's constructor, which only `new` and `super()` call.
    public bool IsClassConstructor { get; init; }

    // The constructor of a class that extends another: `this` is unbound until super() returns.
    public bool IsDerivedConstructor { get; init; }

    // The frame keeps every argument, for `arguments` or a rest parameter.
    public bool NeedsArguments { get; init; }

    public required int[] Code { get; init; }

    public required JsValue[] Constants { get; init; }

    public required PropertyKey[] Keys { get; init; }

    public required FunctionTemplate[] Functions { get; init; }

    public required TemplateSite[] TemplateSites { get; init; }

    // The initial slots of each environment the code pushes: Empty for a lexical binding, else undefined.
    public required JsValue[][] Environments { get; init; }

    // Instruction offsets and the source offsets they start at, ascending.
    public required int[] PositionPcs { get; init; }

    public required int[] PositionOffsets { get; init; }

    public SourcePosition PositionAt(int pc)
    {
        int index = Array.BinarySearch(PositionPcs, pc);
        if (index < 0)
            index = ~index - 1;
        return new SourcePosition(Source, index < 0 ? SourceStart : PositionOffsets[index]);
    }
}

/// <summary>A tagged template's place in the code, and the array of its texts once it has run.</summary>
internal sealed class TemplateSite(string?[] cooked, string[] raw)
{
    public JsArray? Texts { get; private set; }

    public JsArray GetTexts(Realm realm)
    {
        if (Texts is not null)
            return Texts;
        var texts = new JsArray(realm.ArrayPrototype);
        foreach (string? text in cooked)
            texts.Append(text is null ? JsValue.Undefined : text);
        var rawTexts = new JsArray(realm.ArrayPrototype);
        foreach (string text in raw)
            rawTexts.Append(text);
        rawTexts.Restrict(freeze: true);
        texts.Add("raw", rawTexts.AsValue(), PropertyFlags.None);
        texts.Restrict(freeze: true);
        return Texts = texts;
    }
}

/// <summary>A compiled script: its top-level code and the global declarations to make before it runs.</summary>
internal sealed class ProgramCode
{
    public required FunctionTemplate Code { get; init; }

    // var names and top-level function declarations become properties of the global object.
    public required List<string> VarNames { get; init; }

    public required List<(string Name, FunctionTemplate Function)> Functions { get; init; }

    // let, const and class names go into the shared global lexical environment.
    public required List<(string Name, bool IsConst)> LexicalNames { get; init; }
}
