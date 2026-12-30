using Darkraise.Tests.Data.Guards;

namespace Darkraise.Tests.Remote.Guards;

// The Remote module's layer table: which namespace, relative to the root, may reference which besides itself. A
// namespace takes the row with the longest prefix on a dot boundary, and the root namespace is the row "". A row does
// not inherit what the rows it lists may reference.
internal sealed class RemoteLayerTable : ILayerTable
{
    private const string RootRow = "";
    private const string Cryptography = "Cryptography";

    private static readonly Dictionary<string, string[]> Rows = new()
    {
        [RootRow] = [],
        [Cryptography] = [],
        ["Connections"] = [RootRow],
        ["Ssh.Transport"] = [RootRow, Cryptography, "Connections", "Ssh.Keys"],
        ["Ssh.Keys"] = [RootRow, Cryptography],
        ["Ssh.KnownHosts"] = [RootRow, "Ssh.Keys"],
        ["Ssh.Agent"] = [RootRow, "Ssh.Keys"],
        ["Ssh.Authentication"] = [RootRow, "Ssh.Transport", "Ssh.Keys", "Ssh.Agent"],
        ["Ssh.Channels"] = [RootRow, "Ssh.Transport"],
        ["Ssh.Forwarding"] = [RootRow, "Ssh.Channels", "Connections"],
        ["Ssh.Configuration"] = [RootRow],
        ["Ssh"] =
        [
            "Ssh.Transport",
            "Ssh.Keys",
            "Ssh.KnownHosts",
            "Ssh.Agent",
            "Ssh.Authentication",
            "Ssh.Channels",
            "Ssh.Forwarding",
            "Ssh.Configuration",
            RootRow,
            "Connections",
        ],
        ["Sftp"] = [RootRow, "Ssh"],
        ["Telnet"] = [RootRow, "Connections"],
    };

    public static RemoteLayerTable Instance { get; } = new();

    // A target in another assembly, and a type the compiler emitted on its own, is never a layer reference.
    public bool Allows(GuardRules rules, Type source, Type target) =>
        target.Assembly != source.Assembly
        || LayerTable.IsCompilerOwn(rules, target)
        || AllowsNamespace(rules, source, GuardScanner.Outermost(target).Namespace ?? string.Empty);

    // The same question for a type named by a string, whose namespace is the text before its last dot. A string that
    // does not start with the root namespace names nothing.
    public bool AllowsName(GuardRules rules, Type source, string typeName) =>
        !typeName.StartsWith(rules.Root + ".", StringComparison.Ordinal)
        || AllowsNamespace(rules, source, typeName[..typeName.LastIndexOf('.')]);

    // Outside the root only the logging namespace may be referenced, and not from the Cryptography row.
    private static bool AllowsNamespace(GuardRules rules, Type source, string targetNamespace)
    {
        string sourceNamespace = GuardScanner.Outermost(source).Namespace ?? string.Empty;
        string sourceRow = Row(Relative(sourceNamespace, rules.Root) ?? RootRow);
        if (Relative(targetNamespace, rules.Root) is not { } inside)
            return IsUnder(targetNamespace, rules.Logging) && sourceRow != Cryptography;

        string targetRow = Row(inside);
        return targetRow == sourceRow || Rows[sourceRow].Contains(targetRow);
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
}
