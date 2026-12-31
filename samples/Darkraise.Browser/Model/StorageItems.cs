using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Darkraise.Web;

namespace Darkraise.Browser.Model;

/// <summary>
/// The items of an area as its file has them. A text is written as UTF-16: sites keep texts that no other encoding takes, such as
/// packed data with half a surrogate pair.
/// </summary>
/// <param name="Key">Whose items.</param>
/// <param name="Used">When they were read or written last, roughly.</param>
/// <param name="Items">The items.</param>
internal sealed record StorageItems(WebStorageKey Key, DateTimeOffset Used, Dictionary<string, string> Items)
{
    private static ReadOnlySpan<byte> Mark => "DRSTORE1"u8;

    public byte[] ToBytes()
    {
        int size = Mark.Length + sizeof(long) + SizeOf(Key.Site) + SizeOf(Key.Origin);
        foreach ((string name, string value) in Items)
            size += SizeOf(name) + SizeOf(value);
        byte[] bytes = new byte[size];
        Mark.CopyTo(bytes);
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(Mark.Length), Used.ToUnixTimeSeconds());
        Span<byte> rest = bytes.AsSpan(Mark.Length + sizeof(long));
        Put(ref rest, Key.Site);
        Put(ref rest, Key.Origin);
        foreach ((string name, string value) in Items)
        {
            Put(ref rest, name);
            Put(ref rest, value);
        }
        return bytes;
    }

    /// <summary>Reads what <see cref="ToBytes"/> made; null when it is damaged.</summary>
    public static StorageItems? Read(ReadOnlySpan<byte> bytes)
    {
        if (!bytes.StartsWith(Mark) || bytes.Length < Mark.Length + sizeof(long))
            return null;
        long used = BinaryPrimitives.ReadInt64LittleEndian(bytes[Mark.Length..]);
        if (used < 0 || used > DateTimeOffset.MaxValue.ToUnixTimeSeconds())
            return null;
        bytes = bytes[(Mark.Length + sizeof(long))..];
        if (!TryTake(ref bytes, out string? site) || !TryTake(ref bytes, out string? origin))
            return null;
        var items = new Dictionary<string, string>(StringComparer.Ordinal);
        while (!bytes.IsEmpty)
            if (!TryTake(ref bytes, out string? name) || !TryTake(ref bytes, out string? value) || !items.TryAdd(name, value))
                return null;
        return new StorageItems(new WebStorageKey(site, origin), DateTimeOffset.FromUnixTimeSeconds(used), items);
    }

    private static int SizeOf(string text) => sizeof(int) + text.Length * sizeof(char);

    private static void Put(ref Span<byte> to, string text)
    {
        BinaryPrimitives.WriteInt32LittleEndian(to, text.Length);
        MemoryMarshal.AsBytes(text.AsSpan()).CopyTo(to[sizeof(int)..]);
        to = to[SizeOf(text)..];
    }

    private static bool TryTake(ref ReadOnlySpan<byte> from, [NotNullWhen(true)] out string? text)
    {
        text = null;
        if (from.Length < sizeof(int))
            return false;
        int length = BinaryPrimitives.ReadInt32LittleEndian(from);
        from = from[sizeof(int)..];
        if (length < 0 || length > from.Length / sizeof(char))
            return false;
        // Encoding.Unicode would replace half a surrogate pair.
        text = string.Create(
            length,
            from,
            static (to, bytes) => bytes[..(to.Length * sizeof(char))].CopyTo(MemoryMarshal.AsBytes(to))
        );
        from = from[(length * sizeof(char))..];
        return true;
    }
}
