using System.Security.Cryptography;
using System.Text;

namespace Darkraise.Web;

/// <summary>Checks bytes against the hashes that a page says they have (Subresource Integrity).</summary>
internal static class SubresourceIntegrity
{
    // Weakest first.
    private static readonly string[] Algorithms = ["sha256", "sha384", "sha512"];

    /// <summary>Whether a hash is named that is known here; without one any file is taken.</summary>
    public static bool HasHash(string metadata) => Strongest(metadata).Algorithm >= 0;

    /// <summary>Whether the bytes have one of the strongest hashes named; true when none is named that is known here.</summary>
    public static bool Matches(string metadata, ReadOnlySpan<byte> bytes)
    {
        (int strongest, List<string> expected) = Strongest(metadata);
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

    /// <summary>Gets the hashes named that are known here, each with its algorithm, in base64.</summary>
    public static IEnumerable<(string Algorithm, string Hash)> HashesOf(string metadata)
    {
        foreach (string word in metadata.Split([' ', '\t', '\r', '\n', '\f'], StringSplitOptions.RemoveEmptyEntries))
        {
            int dash = word.IndexOf('-');
            string algorithm = dash < 0 ? "" : word[..dash].ToLowerInvariant();
            if (Algorithms.Contains(algorithm))
                yield return (algorithm, word[(dash + 1)..].Split('?')[0].Replace('-', '+').Replace('_', '/'));
        }
    }

    private static (int Algorithm, List<string> Hashes) Strongest(string metadata)
    {
        int strongest = -1;
        var expected = new List<string>();
        foreach ((string name, string hash) in HashesOf(metadata))
        {
            int algorithm = Array.IndexOf(Algorithms, name);
            if (algorithm < strongest)
                continue;
            if (algorithm > strongest)
                expected.Clear();
            strongest = algorithm;
            expected.Add(hash);
        }
        return (strongest, expected);
    }
}
