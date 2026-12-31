using Darkraise.Remote;
using Darkraise.Win32UI.Remote;

namespace Darkraise.Win32UI.Tests.Remote;

// The Credential Manager in memory. Like the real one it compares targets without regard to case, gives an entry's target as
// it was written, and says by error 1168 that there is no such entry, a list without any included.
internal sealed class FakeCredentialVault : ICredentialVault
{
    private const int NotFound = 1168;

    private readonly Lock _gate = new();
    private readonly Dictionary<string, (string Target, byte[] Secret)> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _calls = [];

    // What every call answers, once it is not 0.
    public int Error { get; init; }

    // Runs at the start of each call, on the thread the store chose.
    public Action? Entered { get; init; }

    // What was asked, in order: the function and the target or the filter.
    public IReadOnlyList<string> Calls
    {
        get
        {
            lock (_gate)
            {
                return [.. _calls];
            }
        }
    }

    // An entry that was there before, or that another program wrote.
    public void Put(string target, params byte[] secret)
    {
        lock (_gate)
        {
            _entries[target] = (target, secret.ToArray());
        }
    }

    public byte[]? Find(string target)
    {
        lock (_gate)
        {
            return _entries.TryGetValue(target, out (string Target, byte[] Secret) entry) ? entry.Secret.ToArray() : null;
        }
    }

    public int Read(string target, out RemoteSecret? secret)
    {
        secret = null;
        if (Enter("read", target) is int error and not 0)
        {
            return error;
        }

        if (Find(target) is not { } bytes)
        {
            return NotFound;
        }

        secret = new RemoteSecret(bytes);
        return 0;
    }

    public int Write(string target, ReadOnlySpan<byte> secret)
    {
        if (Enter("write", target) is int error and not 0)
        {
            return error;
        }

        Put(target, secret.ToArray());
        return 0;
    }

    public int Delete(string target)
    {
        if (Enter("delete", target) is int error and not 0)
        {
            return error;
        }

        lock (_gate)
        {
            return _entries.Remove(target) ? 0 : NotFound;
        }
    }

    public int List(string filter, out IReadOnlyList<string> targets)
    {
        targets = [];
        if (Enter("list", filter) is int error and not 0)
        {
            return error;
        }

        string prefix = filter.TrimEnd('*');
        lock (_gate)
        {
            targets =
            [
                .. _entries
                    .Values.Select(entry => entry.Target)
                    .Where(target => target.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)),
            ];
        }

        return targets.Count == 0 ? NotFound : 0;
    }

    private int Enter(string call, string target)
    {
        lock (_gate)
        {
            _calls.Add($"{call} {target}");
        }

        Entered?.Invoke();
        return Error;
    }
}
