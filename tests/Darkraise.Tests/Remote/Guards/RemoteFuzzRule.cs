namespace Darkraise.Tests.Remote.Guards;

// RG8: a namespace of the module that parses bytes from a peer holds a type only once a fuzz target whose id carries
// the namespace's prefix exists, with that target's asset in the verification register.
internal static class RemoteFuzzRule
{
    private const string Root = "Darkraise.Remote";

    public static readonly string[] ParsingNamespaces =
    [
        "Connections",
        "Ssh.Transport",
        "Ssh.Keys",
        "Ssh.KnownHosts",
        "Ssh.Agent",
        "Ssh.Authentication",
        "Ssh.Channels",
        "Ssh.Forwarding",
        "Ssh.Configuration",
        "Sftp",
        "Telnet",
    ];

    public static string Prefix(string parsingNamespace) =>
        "remote-" + parsingNamespace.ToLowerInvariant().Replace('.', '-') + "-";

    public static IReadOnlyList<string> Missing(
        IEnumerable<string> namespaces,
        IEnumerable<string> targetIds,
        IEnumerable<string> assetIds
    )
    {
        string[] held = [.. namespaces];
        string[] targets = [.. targetIds];
        HashSet<string> assets = new(assetIds, StringComparer.Ordinal);
        List<string> missing = [];
        foreach (string parsing in ParsingNamespaces)
        {
            string full = Root + "." + parsing;
            if (!held.Any(name => name == full || name.StartsWith(full + ".", StringComparison.Ordinal)))
                continue;

            string prefix = Prefix(parsing);
            string[] own = [.. targets.Where(id => id.StartsWith(prefix, StringComparison.Ordinal))];
            if (own.Length == 0)
                missing.Add($"{full}: no fuzz target whose id starts with {prefix}");
            foreach (string id in own.Where(id => !assets.Contains("fuzz." + id)))
                missing.Add($"{full}: target {id} has no asset fuzz.{id}");
        }

        return [.. missing.Order(StringComparer.Ordinal)];
    }

    // `Ssh` is matched exactly: its sub-namespaces are parsing namespaces of their own, so a new one has to be listed
    // before Missing can ask it for a target.
    public static IReadOnlyList<string> Unclassified(IEnumerable<string> namespaces) =>
        [
            .. namespaces
                .Where(name => name.StartsWith(Root + ".", StringComparison.Ordinal))
                .Where(name =>
                {
                    string relative = name[(Root.Length + 1)..];
                    return relative != "Ssh"
                        && !IsOrIsUnder(relative, "Cryptography")
                        && !ParsingNamespaces.Any(parsing => IsOrIsUnder(relative, parsing));
                })
                .Distinct()
                .Order(StringComparer.Ordinal),
        ];

    private static bool IsOrIsUnder(string name, string parent) =>
        name == parent || name.StartsWith(parent + ".", StringComparison.Ordinal);
}
