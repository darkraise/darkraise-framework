namespace Darkraise.Scripting.Parsing;

/// <summary>What a module asks of others and gives to them, as its text names it (ECMA-262, ParseModule).</summary>
internal sealed class ModuleSyntax
{
    // The binding of an `export default` that has no name of its own: no script can write it.
    public const string DefaultBinding = "*default*";

    // Each pair of a name and a type once, in the order the text first asks for them.
    public List<ModuleRequestSyntax> Requests { get; } = [];

    // By Binding.ImportIndex.
    public List<ImportSyntax> Imports { get; } = [];

    // The module's own bindings by the names it exports them under.
    public List<(string Name, Binding Local)> LocalExports { get; } = [];

    public List<IndirectExportSyntax> IndirectExports { get; } = [];

    // The requests of `export * from`.
    public List<int> StarExports { get; } = [];

    // `await` stands at the module's top level.
    public bool HasAwait { get; set; }
}

// UnknownAttribute is the key of an import attribute that is not `type`: the module cannot be loaded.
internal readonly record struct ModuleRequestSyntax(string Specifier, string? Type, string? UnknownAttribute, int Offset);

// Name is null for a namespace: `import * as local`.
internal readonly record struct ImportSyntax(int Request, string? Name, int Offset);

// ImportName is null for a namespace: `export * as name from`.
internal readonly record struct IndirectExportSyntax(string Name, int Request, string? ImportName, int Offset);
