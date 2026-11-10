namespace Darkraise.Games.DontStarve.Anim;

using System.Text;

/// <summary>Klei's string hash: h = lower(c) + (h &lt;&lt; 6) + (h &lt;&lt; 16) - h over the UTF-8 bytes, 32-bit.</summary>
public static class KleiHash
{
    public static uint Of(string name) => Of(Encoding.UTF8.GetBytes(name));

    // The game and Klei's Python 2 compiler hash bytes and lower-case ASCII only.
    public static uint Of(ReadOnlySpan<byte> utf8)
    {
        uint h = 0;
        foreach (byte b in utf8)
        {
            uint v = b is >= (byte)'A' and <= (byte)'Z' ? (uint)(b + 32) : b;
            h = unchecked(v + (h << 6) + (h << 16) - h);
        }
        return h;
    }
}

/// <summary>The trailing (hash, name) table of an anim or build file, in stored order.</summary>
public sealed class KleiNameTable
{
    private readonly List<KeyValuePair<uint, string>> entries = [];
    private readonly Dictionary<uint, string> first = [];

    /// <summary>False for a build that ends after its vertex table; it writes back without a table.</summary>
    public bool Present { get; set; } = true;

    public IReadOnlyList<KeyValuePair<uint, string>> Entries => entries;

    public bool TryGetName(uint hash, out string name) => first.TryGetValue(hash, out name!);

    public uint Add(string name)
    {
        uint hash = KleiHash.Of(name);
        if (!first.ContainsKey(hash))
            AddRaw(hash, name);
        Present = true;
        return hash;
    }

    internal void AddRaw(uint hash, string name)
    {
        entries.Add(new(hash, name));
        first.TryAdd(hash, name);
    }

    /// <summary>Drops every entry of <paramref name="hash"/>; <see cref="Present"/> stays as it was.</summary>
    public bool Remove(uint hash)
    {
        first.Remove(hash);
        return entries.RemoveAll(e => e.Key == hash) > 0;
    }

    /// <summary>Replaces the table with <paramref name="entries"/> in the given order, duplicate hashes included (the
    /// first entry of a hash still answers <see cref="TryGetName"/>), and sets <see cref="Present"/>.</summary>
    public void Restore(IEnumerable<KeyValuePair<uint, string>> entries, bool present)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var copy = entries.ToList();
        Clear();
        foreach (var (hash, name) in copy)
            AddRaw(hash, name);
        Present = present;
    }

    internal void Clear()
    {
        entries.Clear();
        first.Clear();
    }
}
