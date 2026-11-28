using System.Runtime.CompilerServices;

namespace Darkraise.Tests.Data.Guards;

// The data module's layer table: which namespace, relative to the root, may reference which. A namespace takes the row
// with the longest prefix on a dot boundary, and the root namespace is the row "".
internal static class LayerTable
{
    private const string RootRow = "";
    private const string Migrations = "Migrations";
    private const string ExtensionSuffix = "DbContextOptionsExtensions";

    private static readonly string[] Providers = ["Postgres", "MySql", "SqlServer", "Sqlite"];

    private static readonly Dictionary<string, string[]> Rows = BuildRows();

    // Whether a type of the scanned assembly may reference another type. A target in another assembly, and a type the
    // compiler emitted on its own, is never a layer reference.
    public static bool Allows(GuardRules rules, Type source, Type target) =>
        target.Assembly != source.Assembly
        || IsCompilerOwn(source)
        || IsCompilerOwn(target)
        || AllowsNamespace(rules, source, GuardScanner.Outermost(target).Namespace ?? string.Empty);

    // The same question for a type named by a string, whose namespace is the text before its last dot. A string that
    // does not start with the root namespace names nothing.
    public static bool AllowsName(GuardRules rules, Type source, string typeName) =>
        !typeName.StartsWith(rules.Root + ".", StringComparison.Ordinal)
        || IsCompilerOwn(source)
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

    private static bool IsCompilerOwn(Type type)
    {
        Type outermost = GuardScanner.Outermost(type);
        return outermost.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false)
            || outermost.Name.StartsWith('<')
            || outermost.Namespace is "System.Runtime.CompilerServices" or "Microsoft.CodeAnalysis";
    }
}
