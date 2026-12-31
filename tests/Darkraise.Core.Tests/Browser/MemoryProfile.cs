using System.Collections.Concurrent;
using Darkraise.Browser.Model;

namespace Darkraise.Tests.Browser;

// A profile that no disk holds, for the tests of the model and of the views (Darkraise.Win32UI.Tests links it).
internal sealed class MemoryProfile : IProfileFolder, ISecretBox, IWebMark
{
    public ConcurrentDictionary<string, byte[]> Files { get; } = new(StringComparer.Ordinal);

    // What was marked, and with which address.
    public ConcurrentQueue<(string Path, string Address)> Marks { get; } = new();

    // What a write fails with; null for a disk that works.
    public Exception? WriteFailure { get; set; }

    // What a deletion fails with.
    public Exception? DeleteFailure { get; set; }

    public byte[]? Read(string name) => Files.GetValueOrDefault(name);

    public void Write(string name, ReadOnlyMemory<byte> content)
    {
        if (WriteFailure is { } failure)
            throw failure;
        Files[name] = content.ToArray();
        _order[name] = Interlocked.Increment(ref _writes);
    }

    // When each file was written, a second after the one before.
    private readonly ConcurrentDictionary<string, int> _order = new(StringComparer.Ordinal);
    private int _writes;

    public IReadOnlyList<ProfileEntry> List(string prefix) =>
        [
            .. Files
                .Where(file => file.Key.StartsWith(prefix, StringComparison.Ordinal))
                .Select(file => new ProfileEntry(
                    file.Key,
                    file.Value.Length,
                    DateTimeOffset.UnixEpoch.AddSeconds(_order.GetValueOrDefault(file.Key))
                )),
        ];

    public void SetAside(string name)
    {
        if (Files.TryRemove(name, out byte[]? content))
            Files[name + ".bad"] = content;
    }

    public void Delete(string name)
    {
        if (DeleteFailure is { } failure && (Files.ContainsKey(name) || Files.ContainsKey(name + ".bad")))
            throw failure;
        Files.TryRemove(name, out _);
        Files.TryRemove(name + ".bad", out _);
    }

    // The locks that somebody has.
    public ConcurrentDictionary<string, bool> Locks { get; } = new(StringComparer.Ordinal);

    public IDisposable? TryLock(string name) => Locks.TryAdd(name, true) ? new Hold(this, name) : null;

    private sealed class Hold(MemoryProfile profile, string name) : IDisposable
    {
        public void Dispose() => profile.Locks.TryRemove(name, out _);
    }

    // No cipher, but nothing that a test could take for the bytes themselves.
    public byte[] Close(ReadOnlySpan<byte> content) => [0x5A, .. Turned(content)];

    public byte[]? Open(ReadOnlySpan<byte> closed) => closed is [0x5A, .. var content] ? Turned(content) : null;

    public void Put(string path, string address) => Marks.Enqueue((path, address));

    private static byte[] Turned(ReadOnlySpan<byte> bytes)
    {
        byte[] turned = bytes.ToArray();
        for (int i = 0; i < turned.Length; i++)
            turned[i] ^= 0xFF;
        return turned;
    }
}
