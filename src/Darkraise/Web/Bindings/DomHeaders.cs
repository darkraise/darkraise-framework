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
    private const string Blanks = " \t\r\n";

    public HeadersGuard Guard { get; set; } = guard;

    public List<NetworkHeader> List { get; } = [];

    public static string Normalized(string value) => value.Trim(Blanks.ToCharArray());

    /// <summary>What a script reads for a name: all values with commas between them, or null.</summary>
    public string? Get(string name)
    {
        Heap.Step(1 + List.Count);
        string? all = null;
        foreach (NetworkHeader header in List)
            if (header.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                all = all is null ? header.Value : $"{all}, {header.Value}";
                Heap.Allocate(Heap.StringBytes(all.Length));
            }
        return all;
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
        Heap.Allocate(Heap.HeaderBytes + 2 * IntPtr.Size);
        // The first way a name is written stays.
        name = List.Find(header => header.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Name ?? name;
        List.Add(new NetworkHeader(name, value));
    }

    public void Set(string name, string value, string doing)
    {
        value = Normalized(value);
        if (!MayChange(name, value, doing) || Guard == HeadersGuard.RequestNoCors && !CrossOriginRules.IsSafe(name, value))
            return;
        Heap.Step(1 + List.Count);
        int first = List.FindIndex(header => header.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (first < 0)
        {
            Add(name, value);
            return;
        }
        List[first] = List[first] with { Value = value };
        int at = 0;
        List.RemoveAll(header => at++ > first && header.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    public void Remove(string name, string doing)
    {
        if (!MayChange(name, "", doing))
            return;
        if (Guard == HeadersGuard.RequestNoCors && !CrossOriginRules.IsSafe(name, "") && !IsRange(name))
            return;
        Heap.Step(1 + List.Count);
        List.RemoveAll(header => header.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>What a script iterates over: names in lower case and in order, each once but for the cookies set.</summary>
    public List<(string Name, string Value)> Sorted()
    {
        Heap.Step(1 + List.Count);
        Heap.Allocate((long)List.Count * 2 * IntPtr.Size);
        var sorted = new List<(string Name, string Value)>();
        foreach (
            IGrouping<string, NetworkHeader> header in List.GroupBy(static header => header.Name.ToLowerInvariant())
                .OrderBy(static group => group.Key, StringComparer.Ordinal)
        )
            if (header.Key == "set-cookie")
                sorted.AddRange(header.Select(cookie => (header.Key, cookie.Value)));
            else
                sorted.Add((header.Key, Get(header.Key)!));
        return sorted;
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        foreach (NetworkHeader header in List)
        {
            tracer.Add(Heap.HeaderBytes + 2 * IntPtr.Size);
            tracer.VisitReference(header.Name);
            tracer.VisitReference(header.Value);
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
        List<(string Name, string Value)> sorted = headers.Sorted();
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
