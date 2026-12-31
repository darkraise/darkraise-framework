using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Web.Networking;

namespace Darkraise.Web.Bindings;

/// <summary>What the headers of a request or an answer let a script change (Fetch §5.1).</summary>
internal enum HeadersGuard
{
    None,
    Immutable,
    Request,
    RequestNoCors,
    Response,
}

/// <summary>A <c>Headers</c>: names with values in the order they came, as they are sent.</summary>
internal sealed class DomHeaders(JsObject prototype, HeadersGuard guard) : JsObject(prototype)
{
    /// <summary>How many a list has at most: a script that adds more gets an error, and of a server's the rest is left out.</summary>
    internal const int MaxCount = 4096;

    private const string Blanks = " \t\r\n";
    private const int HeaderBytes = Heap.HeaderBytes + 2 * 8;

    private readonly List<NetworkHeader> _list = [];

    // What a script iterates over, until the list changes.
    private List<(string Name, string Value)>? _sorted;

    public HeadersGuard Guard { get; set; } = guard;

    public IReadOnlyList<NetworkHeader> List => _list;

    public static string Normalized(string value) => value.Trim(Blanks.ToCharArray());

    /// <summary>What a script reads for a name: all values with commas between them, or null.</summary>
    public string? Get(string name)
    {
        Heap.Step(1 + _list.Count);
        List<string>? values = null;
        foreach (NetworkHeader header in _list)
            if (header.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                (values ??= []).Add(header.Value);
        return values is null ? null : Joined(values);
    }

    /// <summary>Takes the headers of another list, as many as there is room for.</summary>
    public void Take(IEnumerable<NetworkHeader> headers)
    {
        foreach (NetworkHeader header in headers)
        {
            if (_list.Count == MaxCount)
                return;
            Heap.Step();
            Heap.Allocate(HeaderBytes);
            _list.Add(header);
        }
        _sorted = null;
    }

    /// <summary>Adds a value, unless the guard drops it; a failure begins with <paramref name="doing"/>.</summary>
    public void Append(string name, string value, string doing)
    {
        value = Normalized(value);
        if (!MayChange(name, value, doing))
            return;
        if (Guard == HeadersGuard.RequestNoCors)
        {
            string joined = Get(name) is { } known ? $"{known}, {value}" : value;
            if (!CrossOriginRules.IsSafe(name, joined))
                return;
        }
        Add(name, value);
    }

    /// <summary>Adds a value that the page itself gives.</summary>
    public void Add(string name, string value)
    {
        if (_list.Count == MaxCount)
            throw JsException.Range($"More than {MaxCount} headers");
        Heap.Step(1 + _list.Count);
        Heap.Allocate(HeaderBytes);
        // The first way a name is written stays.
        name = _list.Find(header => header.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Name ?? name;
        _list.Add(new NetworkHeader(name, value));
        _sorted = null;
    }

    public void Set(string name, string value, string doing)
    {
        value = Normalized(value);
        if (!MayChange(name, value, doing) || Guard == HeadersGuard.RequestNoCors && !CrossOriginRules.IsSafe(name, value))
            return;
        Heap.Step(1 + _list.Count);
        int first = _list.FindIndex(header => header.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (first < 0)
        {
            Add(name, value);
            return;
        }
        _sorted = null;
        _list[first] = _list[first] with { Value = value };
        int at = 0;
        _list.RemoveAll(header => at++ > first && header.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    public void Remove(string name, string doing)
    {
        if (!MayChange(name, "", doing))
            return;
        if (Guard == HeadersGuard.RequestNoCors && !CrossOriginRules.IsSafe(name, "") && !IsRange(name))
            return;
        Heap.Step(1 + _list.Count);
        _sorted = null;
        _list.RemoveAll(header => header.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>What a script iterates over: names in lower case and in order, each once but for the cookies set.</summary>
    public IReadOnlyList<(string Name, string Value)> Sorted()
    {
        if (_sorted is not null)
            return _sorted;
        Heap.Step(1 + _list.Count);
        Heap.Allocate((long)_list.Count * 4 * IntPtr.Size);
        var sorted = new List<(string Name, string Value)>();
        foreach (
            IGrouping<string, NetworkHeader> header in _list
                .GroupBy(static header => header.Name.ToLowerInvariant())
                .OrderBy(static group => group.Key, StringComparer.Ordinal)
        )
        {
            Heap.Allocate(Heap.StringBytes(header.Key.Length));
            if (header.Key == "set-cookie")
                sorted.AddRange(header.Select(cookie => (header.Key, cookie.Value)));
            else
                sorted.Add((header.Key, Joined([.. header.Select(static one => one.Value)])));
        }
        return _sorted = sorted;
    }

    private static string Joined(List<string> values)
    {
        if (values.Count == 1)
            return values[0];
        long length = values.Sum(static value => (long)value.Length + 2);
        if (length > Realm.MaxStringLength)
            throw JsException.Range("Invalid string length");
        Heap.Allocate(Heap.StringBytes(length));
        Heap.StepText((int)length);
        return string.Join(", ", values);
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        foreach (NetworkHeader header in _list)
        {
            tracer.Add(HeaderBytes);
            tracer.VisitReference(header.Name);
            tracer.VisitReference(header.Value);
        }
        foreach ((string name, string value) in _sorted ?? [])
        {
            tracer.Add(2 * IntPtr.Size);
            tracer.VisitReference(name);
            tracer.VisitReference(value);
        }
    }

    private static bool IsRange(string name) => name.Equals("Range", StringComparison.OrdinalIgnoreCase);

    // Fetch's validate, which throws for what no header may be.
    private bool MayChange(string name, string value, string doing)
    {
        if (!PageRequestHeaders.IsToken(name))
            throw JsException.Type($"{doing}Invalid name");
        if (value.AsSpan().ContainsAny('\0', '\r', '\n'))
            throw JsException.Type($"{doing}Invalid value");
        return Guard switch
        {
            HeadersGuard.Immutable => throw JsException.Type($"{doing}Headers are immutable"),
            // The network leaves this one out: browsers let a script set it.
            HeadersGuard.Request => name.Equals("User-Agent", StringComparison.OrdinalIgnoreCase)
                || !PageRequestHeaders.IsForbidden(name, value),
            HeadersGuard.Response => !name.Equals("Set-Cookie", StringComparison.OrdinalIgnoreCase)
                && !name.Equals("Set-Cookie2", StringComparison.OrdinalIgnoreCase),
            _ => true,
        };
    }
}

/// <summary>An iterator over headers as they are when it comes to them.</summary>
internal sealed class HeadersIterator(JsObject prototype, DomHeaders headers, IterationKind kind) : JsIterator(prototype)
{
    private int _next;

    public override bool MoveNext(Realm realm, out JsValue value)
    {
        value = default;
        IReadOnlyList<(string Name, string Value)> sorted = headers.Sorted();
        if (_next >= sorted.Count)
            return false;
        (string name, string text) = sorted[_next++];
        value =
            kind == IterationKind.Keys ? name
            : kind == IterationKind.Values ? text
            : new JsArray(realm.ArrayPrototype, [name, text]).AsValue();
        return true;
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(headers);
    }
}
