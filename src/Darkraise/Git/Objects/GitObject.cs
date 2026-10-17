using System.Security.Cryptography;
using System.Text;

namespace Darkraise.Git.Objects;

public enum GitObjectType
{
    Commit = 1,
    Tree = 2,
    Blob = 3,
    Tag = 4,
}

public sealed record GitObject(GitObjectType Type, ReadOnlyMemory<byte> Content);

internal static class ObjectId
{
    public const int Length = 20;
    public const int HexLength = 40;

    public static byte[] Parse(string sha)
    {
        ArgumentNullException.ThrowIfNull(sha);
        if (sha.Length != HexLength)
            throw new ArgumentException($"'{sha}' is not a 40-character SHA-1 object id.", nameof(sha));
        try
        {
            return Convert.FromHexString(sha);
        }
        catch (FormatException exception)
        {
            throw new ArgumentException($"'{sha}' is not a hexadecimal object id.", nameof(sha), exception);
        }
    }

    public static string ToHex(ReadOnlySpan<byte> id) => Convert.ToHexStringLower(id);

    // An object's id is the SHA-1 of "<type> <size>\0<content>". Checking it catches every corruption that
    // still inflates cleanly: a damaged entry header, a wrong delta base, or an index pointing at another object.
    public static void Verify(ReadOnlySpan<byte> id, GitObjectType type, ReadOnlySpan<byte> content)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        hash.AppendData(Encoding.ASCII.GetBytes($"{TypeName(type)} {content.Length}\0"));
        hash.AppendData(content);
        Span<byte> actual = stackalloc byte[Length];
        hash.GetHashAndReset(actual);
        if (!actual.SequenceEqual(id))
            throw new InvalidDataException($"Object {ToHex(id)} has content that hashes to {ToHex(actual)}.");
    }

    public static string TypeName(GitObjectType type) =>
        type switch
        {
            GitObjectType.Commit => "commit",
            GitObjectType.Tree => "tree",
            GitObjectType.Blob => "blob",
            GitObjectType.Tag => "tag",
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
        };
}
