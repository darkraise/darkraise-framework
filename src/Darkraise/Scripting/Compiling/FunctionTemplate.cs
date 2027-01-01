using Darkraise.Scripting.Parsing;
using Darkraise.Scripting.Runtime;
using Darkraise.Scripting.Runtime.Trees;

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

    // Its `arguments` name the function, which those of strict code and of parameters with patterns or defaults refuse.
    public bool HasCallee { get; init; }

    public bool IsArrow { get; init; }

    // Calls return a promise; the body runs until its first await. A generator's return its generator object instead.
    public bool IsAsync { get; init; }

    public bool IsGenerator { get; init; }

    // A module's top level: its call makes its functions and waits, and is resumed once to run it.
    public bool IsModule { get; init; }

    public bool IsConstructor { get; init; }

    // A class's constructor, which only `new` and `super()` call.
    public bool IsClassConstructor { get; init; }

    // The constructor of a class that extends another: `this` is unbound until super() returns.
    public bool IsDerivedConstructor { get; init; }

    // The frame keeps every argument, for `arguments` or a rest parameter.
    public bool NeedsArguments { get; init; }

    // A call of it needs nothing but a frame with its parameters.
    public bool IsPlain => _isPlain ??= !NeedsArguments && !IsClassConstructor && !IsAsync && !IsGenerator;

    private bool? _isPlain;

    // The calls and repeated loops the interpreter ran, and the blocks that run it instead once those were many.
    public int Heat;
    public FunctionTree? Tree;

    public required int[] Code { get; init; }

    public required JsValue[] Constants { get; init; }

    public required PropertyKey[] Keys { get; init; }

    // What the last use of each key found, for the next one: of a function that runs.
    public KeySite[] KeySites => _keySites ??= new KeySite[Keys.Length];

    private KeySite[]? _keySites;

    // Parts of the source that messages quote, which instructions name by FirstSourceText less the place here: below the values
    // that stand for no text.
    public required (int Start, int End)[] SourceTexts { get; init; }

    public const int FirstSourceText = PatternText.Nested - 1;

    public string SourceTextAt(int text)
    {
        (int start, int end) = SourceTexts[FirstSourceText - text];
        return Source.Text[start..end];
    }

    public required FunctionTemplate[] Functions { get; init; }

    public required TemplateSite[] TemplateSites { get; init; }

    public required EvalSite[] EvalSites { get; init; }

    // The initial slots of each environment the code pushes: Empty for a lexical binding, else undefined.
    public required JsValue[][] Environments { get; init; }

    // Instruction offsets and the source offsets they start at, ascending.
    public required int[] PositionPcs { get; init; }

    public required int[] PositionOffsets { get; init; }

    // About what it takes in memory, without the functions inside it and the script's text.
    public long KeptBytes
    {
        get
        {
            long bytes =
                TemplateBytes
                + Heap.StringBytes(Name.Length)
                + (long)sizeof(int) * (Code.Length + PositionPcs.Length + PositionOffsets.Length)
                + (long)Heap.ValueBytes * Constants.Length
                + (long)(IntPtr.Size + KeySite.Bytes) * Keys.Length
                + (long)IntPtr.Size * (Functions.Length + SourceTexts.Length)
                + (long)EvalSiteBytes * EvalSites.Length;
            foreach (JsValue constant in Constants)
                bytes += constant.Ref switch
                {
                    string text => Heap.StringBytes(text.Length),
                    JsBigInt big => big.Bytes,
                    _ => 0,
                };
            foreach (PropertyKey key in Keys)
                bytes += key.IsSymbol ? 0 : Heap.StringBytes(key.Name.Length);
            foreach (TemplateSite site in TemplateSites)
                bytes += site.KeptBytes;
            foreach (JsValue[] environment in Environments)
                bytes += Heap.HeaderBytes + (long)Heap.ValueBytes * environment.Length;
            return bytes;
        }
    }

    private const int TemplateBytes = 400;
    private const int EvalSiteBytes = 160;

    public SourcePosition PositionAt(int pc)
    {
        int index = Array.BinarySearch(PositionPcs, pc);
        if (index < 0)
            index = ~index - 1;
        return new SourcePosition(Source, index < 0 ? SourceStart : PositionOffsets[index]);
    }
}

/// <summary>Where a function's name or property key was found the last time.</summary>
internal struct KeySite
{
    // The key's slot in the property map that had it.
    public int Slot;

    // The global let, const or class of that name: once there is one, no other binding hides it.
    public GlobalLexical? Lexical;

    // How many of those there were when the name was looked for among them.
    public int LexicalCount;

    // For objects of one layout, held by its number so that the code keeps no layout alive: the property's index, on the object or that many prototypes up, where it stays until one
    // of those changes.
    public long Layout;
    public int Index;
    public int Hops;
    public long Inheritance;

    // The layout objects had before the key was added to them, as long as no prototype has a say in it.
    public long Before;
    public long AddedAt;

    public static int Bytes => System.Runtime.CompilerServices.Unsafe.SizeOf<KeySite>();

    public void Remember(ObjectLayout? layout, int index, int hops, long inheritance)
    {
        if (layout is null)
            return;
        Layout = layout.Id;
        Index = index;
        Hops = hops;
        Inheritance = inheritance;
    }

    public void RememberAdded(ObjectLayout before, long inheritance)
    {
        Before = before.Id;
        AddedAt = inheritance;
    }
}

/// <summary>A tagged template's place in the code, and the array of its texts once it has run.</summary>
internal sealed class TemplateSite(string?[] cooked, string[] raw)
{
    private JsArray? _texts;

    public long KeptBytes
    {
        get
        {
            long bytes = Heap.ObjectBytes + 2L * IntPtr.Size * raw.Length;
            foreach (string text in raw)
                bytes += Heap.StringBytes(text.Length);
            foreach (string? text in cooked)
                bytes += text is null ? 0 : Heap.StringBytes(text.Length);
            return bytes;
        }
    }

    public JsArray GetTexts(Realm realm, ScriptSource source)
    {
        if (_texts is not null)
            return _texts;
        var texts = new JsArray(realm.ArrayPrototype);
        foreach (string? text in cooked)
            texts.Append(text is null ? JsValue.Undefined : text);
        var rawTexts = new JsArray(realm.ArrayPrototype);
        foreach (string text in raw)
            rawTexts.Append(text);
        rawTexts.Restrict(freeze: true);
        texts.Add("raw", rawTexts.AsValue(), PropertyFlags.None);
        texts.Restrict(freeze: true);
        (source.TemplateTexts ??= new TemplateTexts()).Add(texts);
        return _texts = texts;
    }
}

/// <summary>
/// The arrays of a script's tagged templates that have run. The script's code holds them for as long as one of its functions
/// lives, so any of its functions reaches them all, and a measurement counts them once.
/// </summary>
internal sealed class TemplateTexts() : HeapItem(Heap.ObjectBytes)
{
    private readonly List<JsArray> _made = [];

    public void Add(JsArray texts) => _made.Add(texts);

    internal override void Trace(HeapTracer tracer)
    {
        tracer.Add(Heap.ObjectBytes + (long)_made.Capacity * IntPtr.Size);
        foreach (JsArray texts in _made)
            tracer.Visit(texts);
    }
}

/// <summary>A compiled module: the function that is its top level, and what it imports and exports.</summary>
internal sealed class ModuleCode
{
    public required FunctionTemplate Body { get; init; }

    public required ModuleSyntax Syntax { get; init; }

    // For each of the syntax's local exports, its slot in the module's environment.
    public required int[] ExportSlots { get; init; }
}

/// <summary>The compiled text of an eval, and what it declares in the global scope before it runs.</summary>
internal sealed class EvalCode
{
    // An arrow function whose result is the text's completion value.
    public required FunctionTemplate Code { get; init; }

    public required List<string> VarNames { get; init; }

    // Of functions declared in blocks.
    public required List<string> BlockNames { get; init; }

    public required List<string> FunctionNames { get; init; }
}

/// <summary>A compiled script: its top-level code and the global declarations to make before it runs.</summary>
internal sealed class ProgramCode
{
    public required FunctionTemplate Code { get; init; }

    // var names and top-level function declarations become properties of the global object.
    public required List<string> VarNames { get; init; }

    // Functions declared in blocks are such properties too, where no let or const of an earlier script has the name.
    public required List<string> BlockNames { get; init; }

    public required List<(string Name, FunctionTemplate Function)> Functions { get; init; }

    // let, const and class names go into the shared global lexical environment.
    public required List<(string Name, bool IsConst)> LexicalNames { get; init; }
}

/// <summary>What a message quotes: a text of a function's constants or of its source, which only a message makes.</summary>
internal readonly record struct SourceQuote(FunctionTemplate? Template, int Place)
{
    // Null for one the compiler left out.
    public string? Text =>
        Template is null ? null
        : Place >= 0 ? Template.Constants[Place].AsStringUnchecked
        : Place <= FunctionTemplate.FirstSourceText ? Template.SourceTextAt(Place)
        : null;
}
