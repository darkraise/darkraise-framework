using System.Security.Cryptography;
using System.Text;

namespace Darkraise.Web;

/// <summary>Checks bytes against the hashes that a page says they have (Subresource Integrity).</summary>
internal static class SubresourceIntegrity
{
    // Weakest first.
    private static readonly string[] Algorithms = ["sha256", "sha384", "sha512"];

    /// <summary>Whether the bytes have one of the strongest hashes named; true when none is named that is known here.</summary>
    public static bool Matches(string metadata, ReadOnlySpan<byte> bytes)
    {
        int strongest = -1;
        var expected = new List<string>();
        foreach (string word in metadata.Split([' ', '\t', '\r', '\n', '\f'], StringSplitOptions.RemoveEmptyEntries))
        {
            int dash = word.IndexOf('-');
            int algorithm = dash < 0 ? -1 : Array.IndexOf(Algorithms, word[..dash].ToLowerInvariant());
            if (algorithm < 0 || algorithm < strongest)
                continue;
            if (algorithm > strongest)
                expected.Clear();
            strongest = algorithm;
            expected.Add(word[(dash + 1)..].Split('?')[0].Replace('-', '+').Replace('_', '/'));
        }
        if (strongest < 0)
            return true;
        byte[] hash = strongest switch
        {
            0 => SHA256.HashData(bytes),
            1 => SHA384.HashData(bytes),
            _ => SHA512.HashData(bytes),
        };
        return expected.Contains(Convert.ToBase64String(hash), StringComparer.Ordinal);
    }
}
