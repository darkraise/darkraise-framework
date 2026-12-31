using Darkraise.Scripting.Compiling;
using Darkraise.Scripting.Parsing;

namespace Darkraise.Scripting.Runtime;

/// <summary>A module of an engine: its exports, and the object that names them all.</summary>
internal abstract class ModuleRecord(long bytes) : HeapItem(bytes)
{
    // Holds the namespace, once something asks for it.
    private Environment? _namespace;

    // The module's own exports by name: the place among them (Cell).
    public abstract bool TryGetLocal(string name, out int local);

    // Where an own export is kept, once the module is linked.
    public abstract ModuleCell Cell(int local);

    public abstract IEnumerable<string> OwnExportNames { get; }

    // The namespace as a binding, for `import * as name`. Modules can hand on each other's, so the binding is there
    // before the object is.
    public ModuleCell GetNamespaceCell(Realm realm)
    {
        if (_namespace is { } made)
            return new ModuleCell(made, 0);
        var cell = new Environment([JsValue.Empty], null);
        _namespace = cell;
        try
        {
            cell.Slots[0] = ModuleResolver.MakeNamespace(realm, this).AsValue();
        }
        finally
        {
            if (cell.Slots[0].IsEmpty)
                _namespace = null;
        }
        return new ModuleCell(cell, 0);
    }

    public JsValue GetNamespace(Realm realm) => GetNamespaceCell(realm).Value;

    internal override void Trace(HeapTracer tracer) => tracer.Visit(_namespace);
}

/// <summary>A module of data, whose one export is its value: JSON.</summary>
internal sealed class ValueModule(JsValue value) : ModuleRecord(Bytes)
{
    private const int Bytes = 64;

    private readonly Environment _environment = new([value], null);

    public override IEnumerable<string> OwnExportNames => ["default"];

    public override bool TryGetLocal(string name, out int local)
    {
        local = 0;
        return name == "default";
    }

    public override ModuleCell Cell(int local) => new(_environment, 0);

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Add(Bytes);
        tracer.Visit(_environment);
    }
}

internal enum ModuleStatus
{
    Unlinked,
    Linked,
    Evaluating,

    // Its code, or that of a module it needs, waits at an `await`.
    EvaluatingAsync,
    Evaluated,
}

/// <summary>A module made from JavaScript (ECMA-262, Source Text Module Record).</summary>
internal sealed class SourceModule : ModuleRecord
{
    private const int Bytes = 256;

    private readonly long _bytes;
    private readonly Dictionary<string, int> _locals = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _indirects = new(StringComparer.Ordinal);

    public SourceModule(ModuleCode code, ScriptSource source)
        : base(BytesOf(source))
    {
        _bytes = BytesOf(source);
        Code = code;
        Source = source;
        for (int i = 0; i < Syntax.LocalExports.Count; i++)
            _locals[Syntax.LocalExports[i].Name] = i;
        for (int i = 0; i < Syntax.IndirectExports.Count; i++)
            _indirects[Syntax.IndirectExports[i].Name] = i;
        Requested = new ModuleEntry?[Syntax.Requests.Count];
    }

    private static long BytesOf(ScriptSource source) => Bytes + Heap.StringBytes(source.Text.Length);

    public ModuleCode Code { get; }

    public ScriptSource Source { get; }

    public ModuleSyntax Syntax => Code.Syntax;

    // What the syntax's requests were resolved to, filled as the module's graph is loaded.
    public ModuleEntry?[] Requested { get; }

    // The module and all it needs, however far, are there.
    public bool IsLoaded { get; set; }

    public ModuleStatus Status { get; set; }

    // The module's function, which waits after its functions were made until the module is evaluated.
    public Frame? Frame { get; set; }

    public Environment? Environment { get; set; }

    // The fields of a cyclic module record while it is evaluated and after.
    public JsValue Error { get; set; }

    public bool HasError { get; set; }

    // Ended by a limit, for which no script made an error.
    public bool WasEnded { get; set; }

    public int Index { get; set; }

    public int Ancestor { get; set; }

    public SourceModule? CycleRoot { get; set; }

    // Its place among those that wait, counted from 1; 0 when it never waited, -1 once it is done.
    public long AsyncOrder { get; set; }

    public int PendingDependencies { get; set; }

    public List<SourceModule> AsyncParents { get; } = [];

    // Of the module whose evaluation was asked for.
    public JsPromise? Evaluation { get; set; }

    public ModuleRecord Request(int index) => Requested[index]!.Record!;

    public override IEnumerable<string> OwnExportNames => _locals.Keys.Concat(_indirects.Keys);

    public override bool TryGetLocal(string name, out int local) => _locals.TryGetValue(name, out local);

    public bool TryGetIndirect(string name, out int indirect) => _indirects.TryGetValue(name, out indirect);

    public override ModuleCell Cell(int local) => new(Environment!, Code.ExportSlots[local]);

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Add(_bytes);
        tracer.Visit(Source.Imports);
        tracer.Visit(Source.TemplateTexts);
        tracer.Visit(Environment);
        tracer.Visit(Error);
        tracer.Visit(CycleRoot);
        tracer.Visit(Evaluation);
        Frame?.Trace(tracer);
        foreach (ModuleEntry? entry in Requested)
            tracer.Visit(entry?.Record);
        foreach (SourceModule parent in AsyncParents)
            tracer.Visit(parent);
    }
}
