using Darkraise.Css.Selectors;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

// AbstractRange and StaticRange (DOM §4), Highlight and CSS.highlights (CSS Custom Highlight API 1).
internal sealed partial class DomBindings
{
    private static readonly string[] HighlightTypes = ["highlight", "spelling-error", "grammar-error"];

    private JsObject _abstractRangePrototype = null!;
    private JsObject _highlightPrototype = null!;
    private JsObject _highlightIterator = null!;
    private JsObject _registryPrototype = null!;
    private JsObject _registryIterator = null!;
    private DomHighlightRegistry? _highlights;

    /// <summary>Whether a script registered a highlight.</summary>
    internal bool HasHighlights => _highlights is { Table.Count: > 0 };

    private void HighlightsChanged()
    {
        if (HasHighlights)
            Page.HighlightsChanged();
    }

    /// <summary>Gets the registered highlights, the lowest first: by priority, and those alike in the order they came.</summary>
    internal IEnumerable<RegisteredHighlight> Highlights(ISelectorMeter? meter)
    {
        var found = new List<(string Name, DomHighlight Highlight)>();
        var cursor = new TableCursor(_highlights!.Table);
        while (cursor.MoveNext(out JsValue name, out JsValue highlight))
        {
            meter?.Step(1);
            found.Add((name.AsStringUnchecked, (DomHighlight)highlight.AsObject));
        }
        return found
            .OrderBy(static entry => entry.Highlight.Priority)
            .Select(entry => new RegisteredHighlight(entry.Name, RangesOf(entry.Highlight, meter)));
    }

    private static IEnumerable<(TextAnchor Start, TextAnchor End)> RangesOf(DomHighlight highlight, ISelectorMeter? meter)
    {
        var cursor = new TableCursor(highlight.Table);
        while (cursor.MoveNext(out JsValue range, out _))
        {
            meter?.Step(1);
            if (range.AsObject is DomRange live)
                yield return (live.Start, live.End);
            else if (
                range.AsObject is DomStaticRange still
                && AnchorOf(still.Start, meter) is { } start
                && AnchorOf(still.End, meter) is { } end
            )
                yield return (start, end);
        }
    }

    // Null for an end that is not in its node, or no longer.
    private static TextAnchor? AnchorOf((HtmlNode Node, uint Offset) end, ISelectorMeter? meter)
    {
        if (DataOf(end.Node) is { } data)
            return end.Offset <= data.Length ? new TextAnchor(end.Node, (int)end.Offset) : null;
        HtmlNode? previous = null;
        for (uint i = 0; i < end.Offset; i++)
        {
            meter?.Step(1);
            previous = previous is null ? end.Node.FirstChild : previous.NextSibling;
            if (previous is null)
                return null;
        }
        return new TextAnchor(end.Node, -1, previous);
    }

    private NativeFunction AddAbstractRange()
    {
        JsObject p = _abstractRangePrototype = new JsObject(Realm.ObjectPrototype);
        NativeFunction constructor = Interface("AbstractRange", p, null, null);
        Getter(p, "startContainer", static (realm, self, _) => Of(realm).Wrap(EndsOf(self).Start.Node));
        Getter(p, "startOffset", static (_, self, _) => EndsOf(self).Start.Offset);
        Getter(p, "endContainer", static (realm, self, _) => Of(realm).Wrap(EndsOf(self).End.Node));
        Getter(p, "endOffset", static (_, self, _) => EndsOf(self).End.Offset);
        Getter(
            p,
            "collapsed",
            static (_, self, _) =>
                self.ObjectOrNull is DomRange range
                    ? range.Start == range.End
                    : EndsOf(self) is var (start, end) && ReferenceEquals(start.Node, end.Node) && start.Offset == end.Offset
        );

        JsObject still = new(p);
        Interface(
            "StaticRange",
            still,
            constructor,
            (_, arguments, newTarget) =>
            {
                const string Failed = "Failed to construct 'StaticRange': ";
                if (arguments.Length == 0)
                    throw JsException.Type($"{Failed}1 argument required, but only 0 present.");
                JsObject init =
                    Options(arguments[0], $"{Failed}The provided value is not of type 'StaticRangeInit'.")
                    ?? new JsObject(Realm.ObjectPrototype);
                HtmlNode endNode = Container(init, "endContainer");
                uint endOffset = Operations.ToUint32(Operations.ToNumber(Realm, Member(init, "endOffset")));
                HtmlNode startNode = Container(init, "startContainer");
                uint startOffset = Operations.ToUint32(Operations.ToNumber(Realm, Member(init, "startOffset")));
                if (startNode is HtmlDocumentType || endNode is HtmlDocumentType)
                    throw Realm.DomException(
                        "InvalidNodeTypeError",
                        $"{Failed}Neither startContainer nor endContainer can be a DocumentType or Attribute node."
                    );
                return new DomStaticRange(
                    Realm.PrototypeFor(newTarget, still),
                    (startNode, startOffset),
                    (endNode, endOffset)
                ).AsValue();

                static JsValue Member(JsObject init, string name) =>
                    init.Get(name) is { IsUndefined: false } given
                        ? given
                        : throw JsException.Type(
                            $"{Failed}Failed to read the '{name}' property from 'StaticRangeInit': Required member is undefined."
                        );

                static HtmlNode Container(JsObject init, string name) =>
                    (Member(init, name).ObjectOrNull as DomNode)?.Node
                    ?? throw JsException.Type(
                        $"{Failed}Failed to read the '{name}' property from 'StaticRangeInit': Failed to convert value to 'Node'."
                    );
            },
            1
        );
        return constructor;
    }

    private static ((HtmlNode Node, double Offset) Start, (HtmlNode Node, double Offset) End) EndsOf(JsValue self) =>
        self.ObjectOrNull switch
        {
            DomRange live => ((live.Start.Node, OffsetOf(live.Start)), (live.End.Node, OffsetOf(live.End))),
            DomStaticRange still => (still.Start, still.End),
            _ => throw JsException.Type("Illegal invocation"),
        };

    private void AddHighlights(JsObject css)
    {
        JsObject p = _highlightPrototype = new JsObject(Realm.ObjectPrototype);
        Interface(
            "Highlight",
            p,
            null,
            (_, arguments, newTarget) =>
            {
                var made = new DomHighlight(Realm.PrototypeFor(newTarget, p));
                for (int i = 0; i < arguments.Length; i++)
                {
                    Heap.Step();
                    made.Table.Set(RangeIn(arguments[i], i + 1, "construct 'Highlight'"), JsValue.Undefined);
                }
                return made.AsValue();
            }
        );
        Getter(
            p,
            "priority",
            static (_, self, _) => HighlightThis(self).Priority,
            static (realm, self, arguments) =>
            {
                HighlightThis(self).Priority = Operations.ToInt32(Operations.ToNumber(realm, Argument(arguments, 0)));
                Of(realm).HighlightsChanged();
                return JsValue.Undefined;
            }
        );
        Getter(
            p,
            "type",
            static (_, self, _) => HighlightThis(self).Type,
            static (realm, self, arguments) =>
            {
                string given = Text(realm, Argument(arguments, 0));
                if (HighlightTypes.Contains(given))
                    HighlightThis(self).Type = given;
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "add",
            1,
            static (realm, self, arguments) =>
            {
                RequireArguments(arguments, 1, "add", "Highlight");
                HighlightThis(self).Table.Set(RangeIn(arguments[0], 1, "execute 'add' on 'Highlight'"), JsValue.Undefined);
                Of(realm).HighlightsChanged();
                return self;
            }
        );
        _highlightIterator = Realm.NewIteratorPrototype("Highlight Iterator");
        AddTableMembers(p, "Highlight", static self => HighlightThis(self).Table, _highlightIterator, areNames: false);

        p = _registryPrototype = new JsObject(Realm.ObjectPrototype);
        Interface("HighlightRegistry", p, null, null);
        Method(
            p,
            "get",
            1,
            static (realm, self, arguments) =>
            {
                RequireArguments(arguments, 1, "get", "HighlightRegistry");
                return RegistryThis(self).Table.Get(Text(realm, arguments[0]));
            }
        );
        Method(
            p,
            "set",
            2,
            static (realm, self, arguments) =>
            {
                RequireArguments(arguments, 2, "set", "HighlightRegistry");
                string name = Text(realm, arguments[0]);
                if (arguments[1].ObjectOrNull is not DomHighlight)
                    throw JsException.Type(
                        "Failed to execute 'set' on 'HighlightRegistry': parameter 2 is not of type 'Highlight'."
                    );
                // As in Chrome, one that is set again goes to the end, and so on top.
                RegistryThis(self).Table.Delete(name);
                RegistryThis(self).Table.Set(name, arguments[1]);
                Of(realm).Page.HighlightsChanged();
                return self;
            }
        );
        _registryIterator = Realm.NewIteratorPrototype("HighlightRegistry Iterator");
        AddTableMembers(p, "HighlightRegistry", static self => RegistryThis(self).Table, _registryIterator, areNames: true);
        Getter(
            css,
            "highlights",
            static (realm, _, _) => (Of(realm)._highlights ??= new DomHighlightRegistry(Of(realm)._registryPrototype)).AsValue()
        );
    }

    // What a setlike and a maplike interface have alike. The keys of a maplike are strings.
    private void AddTableMembers(JsObject p, string type, Func<JsValue, OrderedTable> tableOf, JsObject iterators, bool areNames)
    {
        Getter(p, "size", (_, self, _) => tableOf(self).Count);
        Method(p, "has", 1, (realm, self, arguments) => tableOf(self).Has(Key(realm, arguments, "has")));
        Method(
            p,
            "delete",
            1,
            (realm, self, arguments) =>
            {
                bool wasThere = tableOf(self).Delete(Key(realm, arguments, "delete"));
                if (wasThere)
                    Of(realm).Page.HighlightsChanged();
                return wasThere;
            }
        );
        Method(
            p,
            "clear",
            0,
            (realm, self, _) =>
            {
                tableOf(self).Clear();
                Of(realm).Page.HighlightsChanged();
                return JsValue.Undefined;
            }
        );
        Method(p, "forEach", 1, (_, self, arguments) => Realm.ForEachEntry(tableOf(self), self, arguments));
        IterationKind own = areNames ? IterationKind.Entries : IterationKind.Values;
        foreach (
            (string name, IterationKind kind) in new[]
            {
                ("entries", IterationKind.Entries),
                ("keys", IterationKind.Keys),
                ("values", areNames ? IterationKind.Values : IterationKind.Keys),
            }
        )
            Method(p, name, 0, (_, self, _) => Realm.Iterate(tableOf(self), kind, iterators));
        p.Add(Realm.SymbolIterator, p.Get(own == IterationKind.Entries ? "entries" : "values"), PropertyFlags.Hidden);

        JsValue Key(Realm realm, ReadOnlySpan<JsValue> arguments, string method)
        {
            RequireArguments(arguments, 1, method, type);
            return areNames ? Text(realm, arguments[0]) : RangeIn(arguments[0], 1, $"execute '{method}' on '{type}'");
        }
    }

    private static JsValue RangeIn(JsValue given, int number, string doing) =>
        given.ObjectOrNull is DomAbstractRange
            ? given
            : throw JsException.Type($"Failed to {doing}: parameter {number} is not of type 'AbstractRange'.");

    private static DomHighlight HighlightThis(JsValue self) =>
        self.ObjectOrNull as DomHighlight ?? throw JsException.Type("Illegal invocation");

    private static DomHighlightRegistry RegistryThis(JsValue self) =>
        self.ObjectOrNull as DomHighlightRegistry ?? throw JsException.Type("Illegal invocation");
}

/// <summary>A range of either kind.</summary>
internal abstract class DomAbstractRange(JsObject prototype) : JsObject(prototype);

/// <summary>A range that no change moves; its ends may be where nothing is.</summary>
internal sealed class DomStaticRange(JsObject prototype, (HtmlNode Node, uint Offset) start, (HtmlNode Node, uint Offset) end)
    : DomAbstractRange(prototype)
{
    public (HtmlNode Node, uint Offset) Start => start;

    public (HtmlNode Node, uint Offset) End => end;

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Add(Heap.ObjectBytes);
        DomBindings.TraceTree(tracer, start.Node);
        DomBindings.TraceTree(tracer, end.Node);
    }
}

/// <summary>A set of ranges to draw alike.</summary>
internal sealed class DomHighlight(JsObject prototype) : JsObject(prototype)
{
    public OrderedTable Table { get; } = new(withValues: false);

    public int Priority { get; set; }

    public string Type { get; set; } = "highlight";

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(Table);
    }
}

/// <summary>The page's highlights by their names.</summary>
internal sealed class DomHighlightRegistry(JsObject prototype) : JsObject(prototype)
{
    public OrderedTable Table { get; } = new(withValues: true);

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(Table);
    }
}
