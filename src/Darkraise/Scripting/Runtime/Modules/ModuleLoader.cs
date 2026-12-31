using System.Diagnostics.CodeAnalysis;
using Darkraise.Scripting.Parsing;

namespace Darkraise.Scripting.Runtime;

/// <summary>The modules of an engine by address and type, and the loads that wait for more of them.</summary>
internal sealed class ModuleLoader(ScriptEngine engine, Realm realm, IModuleHost host)
{
    // More than any site has, and few enough that an endless chain of imports ends.
    private const int MaxModules = 10_000;

    private const int EntryBytes = 160;

    private readonly Dictionary<(string Address, ModuleType Type), ModuleEntry> _entries = [];
    private readonly HashSet<ModuleGraphLoad> _loads = [];

    public ModuleAddress Resolve(string specifier, ModuleReferrer referrer) => host.Resolve(specifier, referrer);

    // The entry of an address, whose text is asked for the first time it is named.
    public ModuleEntry Get(string address, ModuleType type, ModuleReferrer referrer, object? tag = null)
    {
        if (_entries.TryGetValue((address, type), out ModuleEntry? entry))
            return entry;
        entry = new ModuleEntry(address, type);
        if (_entries.Count >= MaxModules)
        {
            entry.Failure = FetchFailure(entry, $"More than {MaxModules} modules are not loaded");
            return entry;
        }
        Heap.Allocate(EntryBytes + Heap.StringBytes(address.Length));
        _entries.Add((address, type), entry);
        host.Fetch(new ModuleRequest(this, entry, referrer, tag));
        return entry;
    }

    // Loads the graph of an entry; `finished` may come before this returns.
    public void Load(ModuleEntry root, JsPromise? promise, Action<ModuleGraphLoad> finished)
    {
        var load = new ModuleGraphLoad(
            this,
            root,
            load =>
            {
                _loads.Remove(load);
                finished(load);
            }
        )
        {
            Promise = promise,
        };
        _loads.Add(load);
        load.Start();
    }

    public void Complete(ModuleEntry entry, string text, string address, object? origin)
    {
        if (entry.IsSettled)
            return;
        // What stands if a limit ends the reading within a script's task.
        entry.Failure = FetchFailure(entry, "The module was not read to its end");
        entry.Failure = engine.ReadModule(text, address, origin, entry);
        Settle(entry);
    }

    public static void Fail(ModuleEntry entry, string message)
    {
        if (entry.IsSettled)
            return;
        entry.Failure = FetchFailure(entry, message);
        Settle(entry);
    }

    private static void Settle(ModuleEntry entry)
    {
        List<ModuleGraphLoad>? waiting = entry.Waiting;
        entry.Waiting = null;
        foreach (ModuleGraphLoad load in waiting ?? [])
            load.Settled(entry);
    }

    private static ModuleFailure FetchFailure(ModuleEntry entry, string message) =>
        new(new ScriptError(ScriptErrorKind.Exception, "TypeError", message, 1, 1), entry.Address, IsFetch: true);

    // The entry a module's own import names, or why there is none.
    public bool TryResolve(SourceModule module, int request, [NotNullWhen(false)] out ModuleFailure? failure, out JsValue thrown)
    {
        failure = null;
        thrown = default;
        ModuleRequestSyntax syntax = module.Syntax.Requests[request];
        var referrer = new ModuleReferrer(module.Source.ModuleAddress, module.Source.Origin);
        string? refusal = TypeOf(syntax.Type, out ModuleType type);
        var error = ErrorType.TypeError;
        if (syntax.UnknownAttribute is { } unknown)
            (refusal, error) = ($"Invalid attribute key \"{Operations.Shortened(unknown)}\".", ErrorType.SyntaxError);
        ModuleAddress address = default;
        if (refusal is null)
        {
            address = host.Resolve(syntax.Specifier, referrer);
            refusal = address.Refusal;
        }
        if (refusal is null)
        {
            module.Requested[request] = Get(address.Address!, type, referrer);
            return true;
        }
        var position = new SourcePosition(module.Source, syntax.Offset);
        thrown = realm.CreateError(error, refusal, position).AsValue();
        failure = new ModuleFailure(ScriptEngine.ErrorOf(thrown, position), referrer.Address, IsFetch: false);
        return false;
    }

    // The message for a type no module has, or null.
    public static string? TypeOf(string? name, out ModuleType type)
    {
        type = name == "json" ? ModuleType.Json : ModuleType.JavaScript;
        return name is null or "json" ? null : $"\"{Operations.Shortened(name)}\" is not a valid module type.";
    }

    public void Trace(HeapTracer tracer)
    {
        foreach (ModuleEntry entry in _entries.Values)
        {
            tracer.Add(EntryBytes + Heap.StringBytes(entry.Address.Length));
            tracer.Visit(entry.Record);
            tracer.Visit(entry.Thrown);
        }
        foreach (ModuleGraphLoad load in _loads)
            load.Trace(tracer);
    }
}
