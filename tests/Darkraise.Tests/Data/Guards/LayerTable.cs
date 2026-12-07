using System.Runtime.CompilerServices;

namespace Darkraise.Tests.Data.Guards;

// A module's layer table, as the scanner asks it: whether a type may reference another type, and whether it may name
// one by a string.
internal interface ILayerTable
{
    bool Allows(GuardRules rules, Type source, Type target);

    bool AllowsName(GuardRules rules, Type source, string typeName);
}

// The data module's layer table: which namespace, relative to the root, may reference which. A namespace takes the row
// with the longest prefix on a dot boundary, and the root namespace is the row "".
internal static class LayerTable
{
    private const string RootRow = "";
    private const string Migrations = "Migrations";
    private const string ExtensionSuffix = "DbContextOptionsExtensions";

    private static readonly string[] Providers = ["Postgres", "MySql", "SqlServer", "Sqlite"];

    private static readonly Dictionary<string, string[]> Rows = BuildRows();

    public static ILayerTable Data { get; } = new DataTable();

    // Whether a type of the scanned assembly may reference another type. A target in another assembly, and a type the
    // compiler emitted on its own, is never a layer reference. A source is never excused: the compiler emits none of
    // its own types under the root, and a file-local type, whose name also starts with '<', is hand-written.
    public static bool Allows(GuardRules rules, Type source, Type target) =>
        target.Assembly != source.Assembly
        || IsCompilerOwn(rules, target)
        || AllowsNamespace(rules, source, GuardScanner.Outermost(target).Namespace ?? string.Empty);

    // The same question for a type named by a string, whose namespace is the text before its last dot. A string that
    // does not start with the root namespace names nothing.
    public static bool AllowsName(GuardRules rules, Type source, string typeName) =>
        !typeName.StartsWith(rules.Root + ".", StringComparison.Ordinal)
        || AllowsNamespace(rules, source, typeName[..typeName.LastIndexOf('.')]);

    private static Dictionary<string, string[]> BuildRows()
    {
        var rows = new Dictionary<string, string[]>
        {
            ["Drivers"] = [],
            ["Sql"] = ["Drivers"],
            ["Metadata"] = ["Drivers"],
            ["ChangeTracking"] = ["Metadata", "Drivers"],
            ["Query"] = ["Metadata", "Sql", "Drivers", "ChangeTracking"],
            ["Providers"] = ["Drivers", "Sql", "Metadata", "Query", "ChangeTracking"],
            [RootRow] = ["Drivers", "Sql", "Metadata", "ChangeTracking", "Query", "Providers"],
            [Migrations] = [],
        };
        foreach (string provider in Providers)
        {
            rows["Drivers." + provider] = ["Drivers"];
            rows["Providers." + provider] = [.. rows["Providers"], "Providers", "Drivers." + provider];
        }
        return rows;
    }

    private static bool AllowsNamespace(GuardRules rules, Type source, string targetNamespace)
    {
        Type declaring = GuardScanner.Outermost(source);
        string sourceRow = Row(Relative(declaring.Namespace ?? string.Empty, rules.Root) ?? RootRow);
        if (Relative(targetNamespace, rules.Root) is not { } inside)
        {
            return IsUnder(targetNamespace, rules.Logging)
                ? sourceRow != Migrations
                : IsUnder(targetNamespace, rules.DependencyInjection) && sourceRow == RootRow;
        }

        string targetRow = Row(inside);
        return targetRow == sourceRow || Rows[sourceRow].Contains(targetRow) || IsOwnProvider(rules, declaring, targetRow);
    }

    // <X>DbContextOptionsExtensions, declared in the root namespace itself, wires provider X in.
    private static bool IsOwnProvider(GuardRules rules, Type declaring, string targetRow)
    {
        if (declaring.Namespace != rules.Root || !declaring.Name.EndsWith(ExtensionSuffix, StringComparison.Ordinal))
            return false;
        string provider = declaring.Name[..^ExtensionSuffix.Length];
        return Providers.Contains(provider) && (targetRow == "Providers." + provider || targetRow == "Drivers." + provider);
    }

    private static string Row(string relative)
    {
        string best = RootRow;
        foreach (string row in Rows.Keys)
        {
            if (row.Length > best.Length && IsUnder(relative, row))
                best = row;
        }
        return best;
    }

    // The part of a namespace below the root: "" for the root itself, null for a namespace outside it.
    private static string? Relative(string @namespace, string root) =>
        @namespace == root ? string.Empty
        : IsUnder(@namespace, root) ? @namespace[(root.Length + 1)..]
        : null;

    private static bool IsUnder(string @namespace, string parent) =>
        @namespace.StartsWith(parent, StringComparison.Ordinal)
        && (@namespace.Length == parent.Length || @namespace[parent.Length] == '.');

    // The compiler's own types sit outside the root: in the global namespace under a name starting with '<' or with
    // [CompilerGenerated] (the data of a literal, a synthesized collection, an anonymous type), or in the two namespaces
    // of its embedded attributes.
    internal static bool IsCompilerOwn(GuardRules rules, Type target)
    {
        Type outermost = GuardScanner.Outermost(target);
        string @namespace = outermost.Namespace ?? string.Empty;
        if (Relative(@namespace, rules.Root) is not null)
            return false;
        return @namespace.Length == 0
            ? outermost.Name.StartsWith('<') || outermost.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false)
            : @namespace is "System.Runtime.CompilerServices" or "Microsoft.CodeAnalysis";
    }

    private sealed class DataTable : ILayerTable
    {
        public bool Allows(GuardRules rules, Type source, Type target) => LayerTable.Allows(rules, source, target);

        public bool AllowsName(GuardRules rules, Type source, string typeName) => LayerTable.AllowsName(rules, source, typeName);
    }
}
