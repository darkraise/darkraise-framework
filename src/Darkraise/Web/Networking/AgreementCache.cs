namespace Darkraise.Web.Networking;

/// <summary>What was asked: by whom, in whose cache, with or without cookies, and for which address.</summary>
internal readonly record struct AgreementKey(string Partition, string Origin, string Address);

/// <summary>
/// What servers said they take of other origins (Fetch, CORS-preflight cache): the methods and the names of headers that an
/// answer has, for as long as it says. Every member may be called from any thread.
/// </summary>
internal sealed class AgreementCache(TimeProvider clock)
{
    private const int MaxKeys = 512;
    private const int MaxWords = 64;
    private const string Any = "*";

    private readonly Lock _gate = new();
    private readonly Dictionary<AgreementKey, Dictionary<string, DateTimeOffset>> _agreed = [];
    private readonly Queue<AgreementKey> _order = new();

    /// <summary>Whether the server took the method and all of the names before, and that still holds.</summary>
    public bool Covers(AgreementKey key, string method, string[] names)
    {
        DateTimeOffset now = clock.GetUtcNow();
        lock (_gate)
            return _agreed.TryGetValue(key, out Dictionary<string, DateTimeOffset>? words)
                && (Holds(words, MethodWord(method), now) || Holds(words, MethodWord(Any), now))
                && Array.TrueForAll(names, name => Holds(words, name, now) || name != "authorization" && Holds(words, Any, now));
    }

    /// <summary>Notes what the server takes: the first few of the methods and names, where <c>*</c> stands for any.</summary>
    public void Keep(AgreementKey key, IEnumerable<string> methods, IEnumerable<string> names, TimeSpan age)
    {
        if (age <= TimeSpan.Zero)
            return;
        string[] taken =
        [
            .. methods.Select(MethodWord).Concat(names.Select(name => name.ToLowerInvariant())).Distinct().Take(MaxWords),
        ];
        DateTimeOffset end = clock.GetUtcNow() + age;
        lock (_gate)
        {
            if (!_agreed.TryGetValue(key, out Dictionary<string, DateTimeOffset>? words))
            {
                while (_agreed.Count >= MaxKeys)
                    _agreed.Remove(_order.Dequeue());
                _agreed[key] = words = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
                _order.Enqueue(key);
            }
            else if (words.Count + taken.Length > MaxWords)
                words.Clear();
            foreach (string word in taken)
                words[word] = end;
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _agreed.Clear();
            _order.Clear();
        }
    }

    private static bool Holds(Dictionary<string, DateTimeOffset> words, string word, DateTimeOffset now) =>
        words.TryGetValue(word, out DateTimeOffset end) && end > now;

    // No header's name has a space.
    private static string MethodWord(string method) => $"method {method}";
}
