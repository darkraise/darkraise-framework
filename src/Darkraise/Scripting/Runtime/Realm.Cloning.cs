namespace Darkraise.Scripting.Runtime;

/// <summary>A copy of a script's plain data that belongs to no engine: any realm can make its own values of it.</summary>
internal sealed class ClonedData
{
    /// <summary>A primitive or, when it has a node, an object.</summary>
    internal readonly record struct Slot(JsValue Primitive, Node? Node);

    /// <summary>An object: what it is, and what it holds in order. One that stands in two places is one node.</summary>
    internal sealed class Node
    {
        public required NodeKind Kind { get; init; }

        // The bytes of a buffer; for a view its class's name is the text, and its buffer the one item.
        public byte[] Data { get; init; } = [];

        public (int Offset, int Length) Part { get; init; }

        // The value of a wrapper, a date's time, an array's length, a pattern's source or an error's message, if it has one.
        public JsValue Value { get; set; } = JsValue.Undefined;

        // A pattern's flags.
        public string Text { get; init; } = "";

        public ErrorType Error { get; set; }

        public SourcePosition Position { get; init; }

        // The keys are strings but for those of a map or a set.
        public List<(Slot Key, Slot Value)> Items { get; } = [];
    }

    internal enum NodeKind : byte
    {
        Plain,
        Array,
        Map,
        Set,
        Wrapper,
        Date,
        Pattern,
        Error,
        Buffer,
        View,

        // An object that goes along with the data and is not copied: the value is its place among those.
        Given,
    }

    internal Slot Root { get; init; }

    /// <summary>Gets about how much memory the copy takes.</summary>
    public long Bytes { get; init; }

    /// <summary>Gets whether the value is <c>null</c>.</summary>
    public bool IsNull => Root is { Node: null, Primitive.Tag: JsTag.Null };
}

// structuredClone for plain data: primitives, plain objects (as plain objects), arrays, Map, Set, errors and the
// primitive wrappers. A value shared in two places stays shared in the copy.
internal sealed partial class Realm
{
    // `refusal` stands before the message of a value that cannot be cloned.
    public JsValue StructuredClone(JsValue value, string refusal) => FromData(ToData(value, refusal));

    /// <summary>
    /// Copies a value out of the realm; one that cannot be cloned is a DataCloneError. The objects given stand in the copy
    /// for those that <see cref="FromData"/> has in their places.
    /// </summary>
    public ClonedData ToData(JsValue value, string refusal, IReadOnlyList<JsObject>? given = null)
    {
        var writer = new CloneWriter(this, refusal, given ?? []);
        ClonedData.Slot root = writer.Write(value);
        return new ClonedData { Root = root, Bytes = writer.Bytes };
    }

    /// <summary>Makes this realm's own values of a copy.</summary>
    public JsValue FromData(ClonedData data, IReadOnlyList<JsObject>? given = null) =>
        new CloneReader(this, given ?? []).Read(data.Root);

    private sealed class CloneWriter(Realm realm, string refusal, IReadOnlyList<JsObject> given)
    {
        private readonly Dictionary<JsObject, ClonedData.Node> _nodes = new(ReferenceEqualityComparer.Instance);
        private int _depth;

        public long Bytes { get; private set; }

        public ClonedData.Slot Write(JsValue value)
        {
            if (value.Tag == JsTag.Symbol)
                throw realm.DataCloneError($"{refusal}{value} could not be cloned.");
            if (value.ObjectOrNull is not { } source)
            {
                if (value.IsString)
                    Count(Heap.StringBytes(value.StringLength));
                else if (value.Ref is JsBigInt big)
                    Count(big.Bytes);
                return new ClonedData.Slot(value, null);
            }
            if (_nodes.TryGetValue(source, out ClonedData.Node? known))
                return new ClonedData.Slot(default, known);
            if (_depth >= MaxDataDepth)
                throw JsException.Range("Maximum call stack size exceeded");
            Interpreter.EnsureStack();
            Heap.Step();
            _depth++;
            ClonedData.Node node = Copy(source);
            _depth--;
            return new ClonedData.Slot(default, node);
        }

        private void Count(long bytes)
        {
            Heap.Allocate(bytes);
            Bytes += bytes;
        }

        // Known before what it holds is copied, so that a cycle leads back to it.
        private ClonedData.Node Known(JsObject source, ClonedData.Node node)
        {
            Count(Heap.ObjectBytes);
            _nodes[source] = node;
            return node;
        }

        private ClonedData.Node Copy(JsObject source)
        {
            switch (source)
            {
                case JsPrimitiveObject { Primitive.Tag: not JsTag.Symbol } wrapper:
                    return Known(
                        source,
                        new ClonedData.Node { Kind = ClonedData.NodeKind.Wrapper, Value = Write(wrapper.Primitive).Primitive }
                    );
                case JsError error:
                    return CopyError(error);
                case JsArray array:
                {
                    ClonedData.Node node = Known(
                        source,
                        new ClonedData.Node { Kind = ClonedData.NodeKind.Array, Value = array.Length }
                    );
                    CopyProperties(source, node);
                    return node;
                }
                case JsMap map:
                {
                    bool hasValues = map.Table.HasValues;
                    ClonedData.Node node = Known(
                        source,
                        new ClonedData.Node { Kind = hasValues ? ClonedData.NodeKind.Map : ClonedData.NodeKind.Set }
                    );
                    var entries = new List<(JsValue, JsValue)>();
                    var cursor = new TableCursor(map.Table);
                    while (cursor.MoveNext(out JsValue key, out JsValue value))
                        entries.Add((key, value));
                    foreach ((JsValue key, JsValue value) in entries)
                        Add(node, Write(key), hasValues ? Write(value) : new ClonedData.Slot(JsValue.Undefined, null));
                    return node;
                }
                case JsDate date:
                    return Known(source, new ClonedData.Node { Kind = ClonedData.NodeKind.Date, Value = date.Time });
                case JsRegExp regExp:
                    return Known(
                        source,
                        new ClonedData.Node
                        {
                            Kind = ClonedData.NodeKind.Pattern,
                            Value = Write(regExp.Source).Primitive,
                            Text = regExp.Flags,
                        }
                    );
                case JsArrayBuffer buffer:
                    Count(Heap.HeaderBytes + buffer.Data.Length);
                    return Known(source, new ClonedData.Node { Kind = ClonedData.NodeKind.Buffer, Data = [.. buffer.Data] });
                case JsBufferView view:
                {
                    ClonedData.Node node = Known(
                        source,
                        new ClonedData.Node
                        {
                            Kind = ClonedData.NodeKind.View,
                            Text = view.Class,
                            Part = (view.Offset, (view as JsTypedArray)?.Length ?? view.ByteLength),
                        }
                    );
                    Add(node, default, Write(view.Buffer.AsValue()));
                    return node;
                }
                case JsFunction:
                    throw realm.DataCloneError($"{refusal}{FunctionText(source.AsValue())} could not be cloned.");
            }
            for (int i = 0; i < given.Count; i++)
                if (ReferenceEquals(given[i], source))
                    return Known(source, new ClonedData.Node { Kind = ClonedData.NodeKind.Given, Value = i });
            if (source.GetType() != typeof(JsObject))
                throw realm.DataCloneError($"{refusal}{Operations.Describe(source.AsValue())} could not be cloned.");
            ClonedData.Node plain = Known(source, new ClonedData.Node { Kind = ClonedData.NodeKind.Plain });
            CopyProperties(source, plain);
            return plain;
        }

        private void Add(ClonedData.Node node, ClonedData.Slot key, ClonedData.Slot value)
        {
            Count(Heap.ObjectBytes);
            node.Items.Add((key, value));
        }

        private void CopyProperties(JsObject source, ClonedData.Node node)
        {
            foreach (string name in EnumerableStringKeys(source))
            {
                // A getter before it may have deleted it.
                if (source.TryGetOwnProperty(name, out _))
                    Add(node, new ClonedData.Slot(name, null), Write(source.Get(name)));
            }
        }

        private ClonedData.Node CopyError(JsError error)
        {
            JsValue name = error.Get("name");
            ClonedData.Node node = Known(
                error,
                new ClonedData.Node
                {
                    Kind = ClonedData.NodeKind.Error,
                    Position = error.Position,
                    Error = name.IsString
                        ? name.AsStringUnchecked switch
                        {
                            "EvalError" => ErrorType.EvalError,
                            "RangeError" => ErrorType.RangeError,
                            "ReferenceError" => ErrorType.ReferenceError,
                            "SyntaxError" => ErrorType.SyntaxError,
                            "TypeError" => ErrorType.TypeError,
                            "URIError" => ErrorType.UriError,
                            _ => ErrorType.Error,
                        }
                        : ErrorType.Error,
                }
            );
            if (error.TryGetOwnProperty("message", out PropertyDescriptor message))
            {
                JsValue text = message.IsAccessor ? error.Get("message") : message.Value;
                node.Value = Write(Operations.ToString(realm, text)).Primitive;
            }
            if (error.HasOwnProperty("cause"))
                Add(node, new ClonedData.Slot("cause", null), Write(error.Get("cause")));
            return node;
        }
    }

    private sealed class CloneReader(Realm realm, IReadOnlyList<JsObject> given)
    {
        private readonly Dictionary<ClonedData.Node, JsObject> _made = new(ReferenceEqualityComparer.Instance);

        public JsValue Read(ClonedData.Slot slot)
        {
            if (slot.Node is not { } node)
                return slot.Primitive;
            if (_made.TryGetValue(node, out JsObject? known))
                return known.AsValue();
            Interpreter.EnsureStack();
            Heap.Step();
            JsObject made = _made[node] = Make(node);
            if (node.Kind == ClonedData.NodeKind.View)
                return made.AsValue();
            foreach ((ClonedData.Slot key, ClonedData.Slot value) in node.Items)
                if (made is JsMap map)
                    map.Table.Set(Read(key), Read(value));
                else if (made is JsError)
                    made.Add(key.Primitive.AsStringUnchecked, Read(value), PropertyFlags.Hidden);
                else
                    made.CreateDataProperty(key.Primitive.AsStringUnchecked, Read(value));
            return made.AsValue();
        }

        private JsObject Make(ClonedData.Node node)
        {
            switch (node.Kind)
            {
                case ClonedData.NodeKind.Array:
                    var array = new JsArray(realm.ArrayPrototype);
                    array.DefineOwnProperty("length", PropertyDescriptor.ValueOnly(node.Value));
                    return array;
                case ClonedData.NodeKind.Map:
                    return new JsMap(realm._mapPrototype!, true);
                case ClonedData.NodeKind.Set:
                    return new JsMap(realm._setPrototype!, false);
                case ClonedData.NodeKind.Wrapper:
                    return Operations.ToObject(realm, node.Value);
                case ClonedData.NodeKind.Date:
                    return new JsDate(realm._datePrototype!, node.Value.Number);
                case ClonedData.NodeKind.Pattern:
                    return realm.CreateRegExp(node.Value.AsStringUnchecked, node.Text);
                case ClonedData.NodeKind.Error:
                    var error = new JsError(realm.ErrorPrototype(node.Error)) { Position = node.Position };
                    realm.AddStackTo(error);
                    if (node.Value.IsString)
                        error.Add("message", node.Value, PropertyFlags.Hidden);
                    return error;
                case ClonedData.NodeKind.Buffer:
                    Heap.Allocate(Heap.HeaderBytes + node.Data.Length);
                    return realm.NewBuffer([.. node.Data]);
                case ClonedData.NodeKind.View:
                {
                    var buffer = (JsArrayBuffer)Read(node.Items[0].Value).AsObject;
                    int kind = Array.FindIndex(Kinds, kind => JsTypedArray.NameOf(kind) == node.Text);
                    return kind < 0
                        ? new JsDataView(realm._dataViewPrototype!, buffer, node.Part.Offset, node.Part.Length)
                        : new JsTypedArray(
                            realm,
                            realm._typedPrototypes[kind],
                            Kinds[kind],
                            buffer,
                            node.Part.Offset,
                            node.Part.Length
                        );
                }
                case ClonedData.NodeKind.Given:
                    return given[(int)node.Value.Number];
                default:
                    return new JsObject(realm.ObjectPrototype);
            }
        }
    }
}
