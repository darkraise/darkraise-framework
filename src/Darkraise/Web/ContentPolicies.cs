using Darkraise.Web.Networking;

namespace Darkraise.Web;

/// <summary>Reads what a server says in its <c>Content-Security-Policy</c> headers (CSP 3 §2.2).</summary>
internal static class ContentPolicies
{
    /// <summary>Gets what stands in a directive of each policy that has it, of which the first one of the name counts.</summary>
    public static IEnumerable<string[]> Of(IReadOnlyList<NetworkHeader> headers, string directive)
    {
        foreach (string policy in ValuesOf(headers, "Content-Security-Policy"))
        foreach (string part in policy.Split(';'))
        {
            string[] words = part.Split([' ', '\t', '\n', '\f', '\r'], StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0 || !words[0].Equals(directive, StringComparison.OrdinalIgnoreCase))
                continue;
            yield return words[1..];
            break;
        }
    }

    /// <summary>Gets the parts of a header that is a list, however many headers they stand in.</summary>
    public static IEnumerable<string> ValuesOf(IReadOnlyList<NetworkHeader> headers, string name) =>
        headers
            .Where(header => header.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            .SelectMany(header => header.Value.Split(','))
            .Select(value => value.Trim())
            .Where(value => value.Length > 0);
}
