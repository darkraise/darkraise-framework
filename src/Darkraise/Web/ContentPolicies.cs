using Darkraise.Web.Networking;

namespace Darkraise.Web;

/// <summary>Reads what a server says in its <c>Content-Security-Policy</c> headers (CSP 3 §2.2).</summary>
internal static class ContentPolicies
{
    private static readonly char[] Blanks = [' ', '\t', '\n', '\f', '\r'];

    /// <summary>Gets what stands in a directive of each policy that has it, of which the first one of the name counts.</summary>
    public static IEnumerable<string[]> Of(IReadOnlyList<NetworkHeader> headers, string directive)
    {
        foreach (string policy in ValuesOf(headers, "Content-Security-Policy"))
            if (DirectiveOf(policy, directive) is { } found)
                yield return WordsOf(found)[1..];
    }

    /// <summary>Gets the first directive of a name in one policy, as written; null when it has none.</summary>
    public static string? DirectiveOf(string policy, string name) =>
        policy
            .Split(';')
            .Select(part => part.Trim(Blanks))
            .FirstOrDefault(part => WordsOf(part) is [var first, ..] && first.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Gets the words of a directive, the first of which is its name.</summary>
    public static string[] WordsOf(string directive) => directive.Split(Blanks, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Gets the parts of a header that is a list, however many headers they stand in.</summary>
    public static IEnumerable<string> ValuesOf(IReadOnlyList<NetworkHeader> headers, string name) =>
        headers
            .Where(header => header.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            .SelectMany(header => header.Value.Split(','))
            .Select(value => value.Trim())
            .Where(value => value.Length > 0);
}
