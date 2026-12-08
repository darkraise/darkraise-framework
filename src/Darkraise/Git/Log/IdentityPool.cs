using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;

namespace Darkraise.Git.Log;

// One string instance per distinct name, email or text for the life of one read, so a history of thousands of
// commits by a few people keeps a few strings. Not thread-safe: the thread that produces the commits uses it.
internal sealed class IdentityPool
{
    private readonly Dictionary<byte[], string> _bytes = new(ByteSequenceComparer.Instance);
    private readonly Dictionary<byte[], string>.AlternateLookup<ReadOnlySpan<byte>> _byteLookup;
    private readonly Dictionary<string, string> _texts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string>.AlternateLookup<ReadOnlySpan<char>> _textLookup;

    public IdentityPool()
    {
        _byteLookup = _bytes.GetAlternateLookup<ReadOnlySpan<byte>>();
        _textLookup = _texts.GetAlternateLookup<ReadOnlySpan<char>>();
    }

    // A hit allocates nothing; a miss decodes as the git log reader decodes its records.
    public string Get(ReadOnlySpan<byte> utf8)
    {
        if (_byteLookup.TryGetValue(utf8, out var known))
            return known;
        var text = Intern(Encoding.UTF8.GetString(utf8));
        _bytes.Add(utf8.ToArray(), text);
        return text;
    }

    public string Get(ReadOnlySpan<char> text) => _textLookup.TryGetValue(text, out var known) ? known : Intern(text.ToString());

    public string Get(string text) => _texts.TryGetValue(text, out var known) ? known : Intern(text);

    // The other signature when it says the same thing (a commit whose author is its committer), else a new one.
    public GitSignature Signature(string name, string email, DateTimeOffset when, GitSignature? other)
    {
        if (
            other is not null
            && string.Equals(other.Name, name, StringComparison.Ordinal)
            && string.Equals(other.Email, email, StringComparison.Ordinal)
            && other.When.EqualsExact(when)
        )
            return other;
        return new GitSignature(Get(name), Get(email), when);
    }

    private string Intern(string text)
    {
        ref var slot = ref CollectionsMarshal.GetValueRefOrAddDefault(_texts, text, out var exists);
        if (!exists)
            slot = text;
        return slot!;
    }

    private sealed class ByteSequenceComparer : IEqualityComparer<byte[]>, IAlternateEqualityComparer<ReadOnlySpan<byte>, byte[]>
    {
        public static readonly ByteSequenceComparer Instance = new();

        public bool Equals(byte[]? x, byte[]? y) => x.AsSpan().SequenceEqual(y);

        public int GetHashCode(byte[] obj) => GetHashCode(obj.AsSpan());

        public bool Equals(ReadOnlySpan<byte> alternate, byte[] other) => alternate.SequenceEqual(other);

        public int GetHashCode(ReadOnlySpan<byte> alternate)
        {
            var hash = new HashCode();
            hash.AddBytes(alternate);
            return hash.ToHashCode();
        }

        public byte[] Create(ReadOnlySpan<byte> alternate) => alternate.ToArray();
    }
}

// A commit's 20 ID bytes as a dictionary key.
internal readonly record struct ObjectIdKey(ulong High, ulong Middle, uint Low)
{
    public static ObjectIdKey Of(ReadOnlySpan<byte> id) =>
        new(
            BinaryPrimitives.ReadUInt64BigEndian(id),
            BinaryPrimitives.ReadUInt64BigEndian(id[8..]),
            BinaryPrimitives.ReadUInt32BigEndian(id[16..])
        );

    // From 40 hex digits, upper or lower case; false for anything else, such as a SHA-256 repository's 64 digits.
    public static bool TryFromHex(ReadOnlySpan<byte> hex, out ObjectIdKey key)
    {
        Span<byte> id = stackalloc byte[20];
        if (
            hex.Length != 40
            || Convert.FromHexString(hex, id, out _, out var written) != System.Buffers.OperationStatus.Done
            || written != 20
        )
        {
            key = default;
            return false;
        }
        key = Of(id);
        return true;
    }
}
