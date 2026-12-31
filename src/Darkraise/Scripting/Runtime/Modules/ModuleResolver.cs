using Darkraise.Scripting.Parsing;

namespace Darkraise.Scripting.Runtime;

/// <summary>Finds which module's binding a name stands for (ResolveExport), and links a loaded graph.</summary>
internal static class ModuleResolver
{
    // What a namespace is among a module's exports.
    private const int WholeModule = -1;

    private readonly record struct Export(ModuleRecord Module, int Local)
    {
        public ModuleCell Cell(Realm realm) => Local == WholeModule ? Module.GetNamespaceCell(realm) : Module.Cell(Local);
    }

    // The search for one name. A module that hands the name on is asked once.
    private sealed class Search
    {
        private HashSet<(ModuleRecord, string)>? _asked;

        // The two requests whose `export *` give different bindings, once that is found.
        public (string First, string Second)? Conflict;

        public bool Enter(ModuleRecord module, string name)
        {
            Interpreter.EnsureStack();
            return (_asked ??= []).Add((module, name));
        }

        public Export? Find(ModuleRecord module, string name)
        {
            Heap.Step();
            if (module.TryGetLocal(name, out int local))
                return new Export(module, local);
            if (module is not SourceModule source || !Enter(module, name))
                return null;
            ModuleSyntax syntax = source.Syntax;
            if (source.TryGetIndirect(name, out int indirect))
            {
                IndirectExportSyntax export = syntax.IndirectExports[indirect];
                ModuleRecord from = source.Request(export.Request);
                return export.ImportName is null ? new Export(from, WholeModule) : Find(from, export.ImportName);
            }
            if (name == "default")
                return null;
            Export? found = null;
            int foundIn = 0;
            foreach (int request in syntax.StarExports)
            {
                Export? other = Find(source.Request(request), name);
                if (Conflict is not null)
                    return null;
                if (other is null || other == found)
                    continue;
                if (found is not null)
                {
                    Conflict = (syntax.Requests[foundIn].Specifier, syntax.Requests[request].Specifier);
                    return null;
                }
                found = other;
                foundIn = request;
            }
            return found;
        }
    }

    public static ModuleNamespace MakeNamespace(Realm realm, ModuleRecord module)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        CollectNames(module, names, [], isStar: false);
        var cells = new Dictionary<string, ModuleCell>(StringComparer.Ordinal);
        foreach (string name in names)
        {
            if (new Search().Find(module, name) is { } export)
                cells[name] = export.Cell(realm);
        }
        List<string> sorted = [.. cells.Keys];
        sorted.Sort(StringComparer.Ordinal);
        return new ModuleNamespace(realm, sorted, cells);
    }

    // GetExportedNames: `export *` hands on all but the default.
    private static void CollectNames(ModuleRecord module, HashSet<string> names, HashSet<ModuleRecord> visited, bool isStar)
    {
        Heap.Step();
        Interpreter.EnsureStack();
        if (!visited.Add(module))
            return;
        foreach (string name in module.OwnExportNames)
        {
            Heap.Step();
            if (!isStar || name != "default")
                names.Add(name);
        }
        if (module is not SourceModule source)
            return;
        foreach (int request in source.Syntax.StarExports)
            CollectNames(source.Request(request), names, visited, isStar: true);
    }

    // Link: every import and re-export of the graph is resolved, then each module makes its environment with its
    // functions, then the imports are bound, since the modules of a cycle need each other's environment. What throws
    // leaves the graph as it was.
    public static void Link(Realm realm, ModuleRecord root)
    {
        List<SourceModule> modules = Unlinked(root);
        var imports = new List<Export[]>(modules.Count);
        foreach (SourceModule module in modules)
            imports.Add(ResolveNames(module));
        foreach (SourceModule module in modules)
            realm.InstantiateModule(module);
        for (int i = 0; i < modules.Count; i++)
            modules[i].Source.Imports = new ModuleImports(Array.ConvertAll(imports[i], export => export.Cell(realm)));
        foreach (SourceModule module in modules)
            module.Status = ModuleStatus.Linked;
    }

    // The modules to link, those a module needs before it, in the order the standard links them.
    private static List<SourceModule> Unlinked(ModuleRecord root)
    {
        var order = new List<SourceModule>();
        var visited = new HashSet<SourceModule>();
        var open = new Stack<(SourceModule Module, int Next)>();
        Open(root);
        while (open.TryPop(out (SourceModule Module, int Next) top))
        {
            Heap.Step();
            if (top.Next == top.Module.Requested.Length)
            {
                order.Add(top.Module);
                continue;
            }
            open.Push((top.Module, top.Next + 1));
            Open(top.Module.Request(top.Next));
        }
        return order;

        void Open(ModuleRecord record)
        {
            if (record is SourceModule { Status: ModuleStatus.Unlinked } module && visited.Add(module))
                open.Push((module, 0));
        }
    }

    private static Export[] ResolveNames(SourceModule module)
    {
        ModuleSyntax syntax = module.Syntax;
        foreach (IndirectExportSyntax export in syntax.IndirectExports)
        {
            if (export.ImportName is not null)
                Resolve(module, export.Request, export.ImportName, export.Offset);
        }
        Heap.Allocate((long)syntax.Imports.Count * Heap.ValueBytes);
        var imports = new Export[syntax.Imports.Count];
        for (int i = 0; i < imports.Length; i++)
        {
            ImportSyntax import = syntax.Imports[i];
            imports[i] = import.Name is null
                ? new Export(module.Request(import.Request), WholeModule)
                : Resolve(module, import.Request, import.Name, import.Offset);
        }
        return imports;
    }

    private static Export Resolve(SourceModule module, int request, string name, int offset)
    {
        var search = new Search();
        if (search.Find(module.Request(request), name) is { } export)
            return export;
        string specifier = module.Syntax.Requests[request].Specifier;
        JsException error = JsException.Syntax(
            search.Conflict is { } conflict
                ? $"The requested module '{specifier}' contains conflicting star exports for name '{name}' with the previous "
                    + $"requested module '{conflict.Second}'"
                : $"The requested module '{specifier}' does not provide an export named '{name}'"
        );
        error.Position = new SourcePosition(module.Source, offset);
        throw error;
    }
}
