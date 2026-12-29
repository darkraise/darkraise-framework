using System.Globalization;
using System.Text;

namespace Darkraise.Scripting.Runtime;

// JSON and structuredClone. Parsing and the reviver's walk keep their own stacks, so data of any depth reads; writing
// and cloning recurse, to a depth of 256, and a cycle is a TypeError (D10).
internal sealed partial class Realm
{
    public const int MaxDataDepth = 256;

    public JsObject DomExceptionPrototype { get; private set; } = null!;

    private void AddJson()
    {
        var json = new JsObject(ObjectPrototype);
        GlobalObject.Add("JSON", json.AsValue(), PropertyFlags.Hidden);
        Method(
            json,
            "parse",
            2,
            static (realm, _, arguments) =>
            {
                string text = Operations.ToString(realm, Argument(arguments, 0));
                Heap.StepText(text.Length);
                JsValue result = new JsonParser(realm, text).Parse();
                if (Argument(arguments, 1).ObjectOrNull is not JsFunction reviver)
                    return result;
                var root = new JsObject(realm.ObjectPrototype);
                root.CreateDataProperty("", result);
                return Revive(realm, root, reviver);
            }
        );
        Method(json, "stringify", 3, static (realm, _, arguments) => Stringify(realm, arguments));
        json.Add(SymbolToStringTag, "JSON", PropertyFlags.Configurable);
    }

    // InternalizeJSONProperty over a stack: each value's children are revived before it.
    private static JsValue Revive(Realm realm, JsObject root, JsFunction reviver)
    {
        var stack = new Stack<ReviveFrame>();
        stack.Push(ReviveFrame.For(realm, root, ""));
        while (true)
        {
            ReviveFrame frame = stack.Peek();
            if (frame.Next < frame.Count)
            {
                string child = frame.Keys is { } keys ? keys[(int)frame.Next] : NumberFormatter.ToString((double)frame.Next);
                frame.Next++;
                Heap.Step();
                stack.Push(ReviveFrame.For(realm, frame.Value.AsObject, child));
                continue;
            }
            JsValue revived = reviver.Call(frame.Holder.AsValue(), [frame.Name, frame.Value]);
            stack.Pop();
            if (stack.Count == 0)
                return revived;
            JsObject parent = stack.Peek().Value.AsObject;
            if (revived.IsUndefined)
                parent.Delete(frame.Name);
            else
                parent.CreateDataProperty(frame.Name, revived);
        }
    }

    private sealed class ReviveFrame
    {
        public required JsObject Holder;
        public required string Name;
        public JsValue Value;
        public List<string>? Keys;
        public long Count;
        public long Next;

        public static ReviveFrame For(Realm realm, JsObject holder, string name)
        {
            var frame = new ReviveFrame
            {
                Holder = holder,
                Name = name,
                Value = holder.Get(name),
            };
            if (frame.Value.ObjectOrNull is JsArray array)
                frame.Count = Operations.LengthOf(realm, array);
            else if (frame.Value.ObjectOrNull is { } obj)
            {
                frame.Keys = EnumerableStringKeys(obj);
                frame.Count = frame.Keys.Count;
            }
            return frame;
        }
    }

    private static List<string> EnumerableStringKeys(JsObject obj)
    {
        var keys = new List<PropertyKey>();
        obj.CollectOwnKeys(keys);
        var names = new List<string>(keys.Count);
        foreach (PropertyKey key in keys)
        {
            Heap.Step();
            if (!key.IsSymbol && obj.TryGetOwnProperty(key, out PropertyDescriptor own) && own.Enumerable)
                names.Add(key.Name);
        }
        return names;
    }

    internal static JsValue Stringify(Realm realm, ReadOnlySpan<JsValue> arguments)
    {
        JsValue replacerArgument = Argument(arguments, 1);
        JsFunction? replacer = replacerArgument.ObjectOrNull as JsFunction;
        List<string>? keys = null;
        if (replacer is null && replacerArgument.ObjectOrNull is JsArray list)
        {
            keys = [];
            var seen = new HashSet<string>(StringComparer.Ordinal);
            long length = Operations.LengthOf(realm, list);
            for (long i = 0; i < length; i++)
            {
                JsValue item = ElementAt(list, i);
                string? key = item.Tag switch
                {
                    JsTag.String or JsTag.Number => Operations.ToString(realm, item),
                    JsTag.Object when item.AsObject is JsPrimitiveObject { Primitive.Tag: JsTag.String or JsTag.Number } =>
                        Operations.ToString(realm, item),
                    _ => null,
                };
                if (key is not null && seen.Add(key))
                    keys.Add(key);
            }
        }
        JsValue space = Argument(arguments, 2);
        if (space.ObjectOrNull is JsPrimitiveObject { Primitive.Tag: JsTag.Number })
            space = Operations.ToNumber(realm, space);
        else if (space.ObjectOrNull is JsPrimitiveObject { Primitive.Tag: JsTag.String })
            space = Operations.ToString(realm, space);
        string gap =
            space.IsNumber ? new string(' ', (int)Math.Clamp(Operations.ToIntegerOrInfinity(space.Number), 0, 10))
            : space.IsString ? space.AsStringUnchecked[..Math.Min(10, space.StringLength)]
            : "";
        var wrapper = new JsObject(realm.ObjectPrototype);
        wrapper.CreateDataProperty("", Argument(arguments, 0));
        var writer = new JsonWriter(realm, replacer, keys, gap);
        if (!writer.Property(wrapper, ""))
            return JsValue.Undefined;
        return writer.Result();
    }

    private sealed class JsonWriter(Realm realm, JsFunction? replacer, List<string>? keys, string gap)
    {
        private readonly StringBuilder _text = new();
        private readonly List<JsObject> _stack = [];
        private readonly List<string> _path = [];
        private string _indent = "";

        public JsValue Result()
        {
            Heap.Allocate(Heap.StringBytes(_text.Length));
            return _text.ToString();
        }

        // SerializeJSONProperty: false, and nothing written, for a value JSON has no text for.
        public bool Property(JsObject holder, string key)
        {
            JsValue value = holder.Get(key);
            if (value.IsObject && Operations.GetValue(realm, value, "toJSON").ObjectOrNull is JsFunction toJson)
                value = toJson.Call(value, [key]);
            if (replacer is not null)
                value = replacer.Call(holder.AsValue(), [key, value]);
            if (value.ObjectOrNull is JsPrimitiveObject wrapper)
            {
                value = wrapper.Primitive.Tag switch
                {
                    JsTag.Number => Operations.ToNumber(realm, value),
                    JsTag.String => Operations.ToString(realm, value),
                    JsTag.Boolean => wrapper.Primitive,
                    _ => value,
                };
            }
            switch (value.Tag)
            {
                case JsTag.Null:
                    Append("null");
                    return true;
                case JsTag.Boolean:
                    Append(value.Number != 0 ? "true" : "false");
                    return true;
                case JsTag.String:
                    Quote(value.AsStringUnchecked);
                    return true;
                case JsTag.Number:
                    Append(double.IsFinite(value.Number) ? NumberFormatter.ToString(value.Number) : "null");
                    return true;
                case JsTag.Object when !value.AsObject.IsCallable:
                    Container(value.AsObject, key);
                    return true;
                default:
                    return false;
            }
        }

        private void Container(JsObject value, string key)
        {
            int cycle = _stack.IndexOf(value);
            if (cycle >= 0)
                throw JsException.Type(CycleMessage(cycle, _stack[^1] is JsArray ? $"index {key}" : $"property '{key}'"));
            if (_stack.Count >= MaxDataDepth)
                throw JsException.Range("Maximum call stack size exceeded");
            Interpreter.EnsureStack();
            _stack.Add(value);
            _path.Add(
                _stack.Count == 1 ? ""
                : _path.Count > 0 && _stack[^2] is JsArray ? $"index {key}"
                : $"property '{key}'"
            );
            string outer = _indent;
            _indent += gap;
            bool isArray = value is JsArray;
            Append(isArray ? "[" : "{");
            bool any = false;
            if (isArray)
            {
                long length = Operations.LengthOf(realm, value);
                for (long i = 0; i < length; i++)
                {
                    Heap.Step();
                    Separator(any);
                    any = true;
                    if (!Property(value, NumberFormatter.ToString((double)i)))
                        Append("null");
                }
            }
            else
            {
                foreach (string name in keys ?? EnumerableStringKeys(value))
                {
                    Heap.Step();
                    int mark = _text.Length;
                    Separator(any);
                    Quote(name);
                    Append(gap.Length == 0 ? ":" : ": ");
                    if (Property(value, name))
                        any = true;
                    else
                        _text.Length = mark;
                }
            }
            _indent = outer;
            if (any && gap.Length > 0)
                Append("\n").Append(_indent);
            Append(isArray ? "]" : "}");
            _stack.RemoveAt(_stack.Count - 1);
            _path.RemoveAt(_path.Count - 1);
        }

        private void Separator(bool any)
        {
            if (any)
                Append(",");
            if (gap.Length > 0)
                Append("\n").Append(_indent);
        }

        // V8's message, which names the path around the cycle.
        private string CycleMessage(int start, string closing)
        {
            var message = new StringBuilder("Converting circular structure to JSON");
            message.Append(
                CultureInfo.InvariantCulture,
                $"\n    --> starting at object with constructor '{ConstructorOf(_stack[start])}'"
            );
            for (int i = start + 1; i < _stack.Count; i++)
                message.Append(
                    CultureInfo.InvariantCulture,
                    $"\n    |     {_path[i]} -> object with constructor '{ConstructorOf(_stack[i])}'"
                );
            return message.Append(CultureInfo.InvariantCulture, $"\n    --- {closing} closes the circle").ToString();
        }

        private static string ConstructorOf(JsObject obj)
        {
            string text = Operations.Describe(obj.AsValue());
            return text.StartsWith("#<", StringComparison.Ordinal) ? text[2..^1] : "Object";
        }

        private JsonWriter Append(string part)
        {
            if (_text.Length + (long)part.Length > MaxStringLength)
                throw JsException.Range("Invalid string length");
            Heap.Allocate(2L * part.Length);
            _text.Append(part);
            return this;
        }

        private void Quote(string text)
        {
            Heap.StepText(text.Length);
            var quoted = new StringBuilder(text.Length + 2).Append('"');
            for (int i = 0; i < text.Length; i++)
            {
                Heap.Pace(i);
                char c = text[i];
                switch (c)
                {
                    case '"':
                        quoted.Append("\\\"");
                        break;
                    case '\\':
                        quoted.Append("\\\\");
                        break;
                    case '\b':
                        quoted.Append("\\b");
                        break;
                    case '\f':
                        quoted.Append("\\f");
                        break;
                    case '\n':
                        quoted.Append("\\n");
                        break;
                    case '\r':
                        quoted.Append("\\r");
                        break;
                    case '\t':
                        quoted.Append("\\t");
                        break;
                    default:
                        if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                            quoted.Append(c).Append(text[++i]);
                        else if (c < ' ' || char.IsSurrogate(c))
                            quoted.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else
                            quoted.Append(c);
                        break;
                }
            }
            Append(quoted.Append('"').ToString());
        }
    }

    // structuredClone for plain data: primitives, plain objects (as plain objects), arrays, Map, Set, errors and the
    // primitive wrappers. A value shared in two places stays shared in the copy.
    private void AddStructuredClone()
    {
        DomExceptionPrototype = new JsObject(ErrorPrototype(ErrorType.Error));
        DomExceptionPrototype.Add(SymbolToStringTag, "DOMException", PropertyFlags.Configurable);
        Method(
            GlobalObject,
            "structuredClone",
            1,
            static (realm, _, arguments) =>
            {
                if (arguments.Length == 0)
                    throw JsException.Type(
                        "Failed to execute 'structuredClone' on 'Window': 1 argument required, but only 0 present."
                    );
                return realm.StructuredClone(arguments[0], "Failed to execute 'structuredClone' on 'Window': ");
            }
        );
    }

    // `refusal` stands before the message of a value that cannot be cloned.
    public JsValue StructuredClone(JsValue value, string refusal) => new Cloner(this, refusal).Clone(value);

    private JsException DataCloneError(string message) => DomException("DataCloneError", message);

    // A DOMException of a name, with the legacy code the standard gives it (0 for the newer names).
    public JsException DomException(string name, string message) => new(NewDomException(DomExceptionPrototype, name, message));

    public JsValue NewDomException(JsObject prototype, string name, string message)
    {
        var error = new JsError(prototype) { Position = Interpreter.CurrentPosition };
        AddStackTo(error);
        error.Add("message", message, PropertyFlags.Hidden);
        error.Add("name", name, PropertyFlags.Hidden);
        int code = name.Length == 0 ? 0 : Array.IndexOf(DomExceptionNames, name) + 1;
        error.Add("code", code, PropertyFlags.Hidden);
        return error.AsValue();
    }

    // Web IDL §2.8.1: the names that have a legacy code, by it; empty for a code no exception has now.
    private static readonly string[] DomExceptionNames =
    [
        "IndexSizeError",
        "",
        "HierarchyRequestError",
        "WrongDocumentError",
        "InvalidCharacterError",
        "",
        "NoModificationAllowedError",
        "NotFoundError",
        "NotSupportedError",
        "InUseAttributeError",
        "InvalidStateError",
        "SyntaxError",
        "InvalidModificationError",
        "NamespaceError",
        "InvalidAccessError",
        "",
        "TypeMismatchError",
        "SecurityError",
        "NetworkError",
        "AbortError",
        "URLMismatchError",
        "QuotaExceededError",
        "TimeoutError",
        "InvalidNodeTypeError",
        "DataCloneError",
    ];

    // The constants of DOMException.
    public static readonly (string Name, int Value)[] DomExceptionCodes =
    [
        ("INDEX_SIZE_ERR", 1),
        ("DOMSTRING_SIZE_ERR", 2),
        ("HIERARCHY_REQUEST_ERR", 3),
        ("WRONG_DOCUMENT_ERR", 4),
        ("INVALID_CHARACTER_ERR", 5),
        ("NO_DATA_ALLOWED_ERR", 6),
        ("NO_MODIFICATION_ALLOWED_ERR", 7),
        ("NOT_FOUND_ERR", 8),
        ("NOT_SUPPORTED_ERR", 9),
        ("INUSE_ATTRIBUTE_ERR", 10),
        ("INVALID_STATE_ERR", 11),
        ("SYNTAX_ERR", 12),
        ("INVALID_MODIFICATION_ERR", 13),
        ("NAMESPACE_ERR", 14),
        ("INVALID_ACCESS_ERR", 15),
        ("VALIDATION_ERR", 16),
        ("TYPE_MISMATCH_ERR", 17),
        ("SECURITY_ERR", 18),
        ("NETWORK_ERR", 19),
        ("ABORT_ERR", 20),
        ("URL_MISMATCH_ERR", 21),
        ("QUOTA_EXCEEDED_ERR", 22),
        ("TIMEOUT_ERR", 23),
        ("INVALID_NODE_TYPE_ERR", 24),
        ("DATA_CLONE_ERR", 25),
    ];

    private sealed class Cloner(Realm realm, string refusal)
    {
        private readonly Dictionary<JsObject, JsObject> _copies = new(ReferenceEqualityComparer.Instance);
        private int _depth;

        public JsValue Clone(JsValue value)
        {
            if (value.Tag == JsTag.Symbol)
                throw realm.DataCloneError($"{refusal}{value} could not be cloned.");
            if (value.ObjectOrNull is not { } source)
                return value;
            if (_copies.TryGetValue(source, out JsObject? done))
                return done.AsValue();
            if (_depth >= MaxDataDepth)
                throw JsException.Range("Maximum call stack size exceeded");
            Interpreter.EnsureStack();
            Heap.Step();
            _depth++;
            JsObject copy = Copy(source);
            _depth--;
            return copy.AsValue();
        }

        // Known before what it holds is copied, so that a cycle leads back to it.
        private T Known<T>(JsObject source, T copy)
            where T : JsObject
        {
            _copies[source] = copy;
            return copy;
        }

        private JsObject Copy(JsObject source)
        {
            switch (source)
            {
                case JsPrimitiveObject { Primitive.Tag: not JsTag.Symbol } wrapper:
                    return Known(source, Operations.ToObject(realm, wrapper.Primitive));
                case JsError error:
                    return CopyError(error);
                case JsArray array:
                {
                    JsArray copy = Known(source, new JsArray(realm.ArrayPrototype));
                    copy.DefineOwnProperty("length", PropertyDescriptor.ValueOnly(array.Length));
                    CopyProperties(source, copy);
                    return copy;
                }
                case JsMap map:
                {
                    JsMap copy = Known(
                        source,
                        new JsMap(map.Table.HasValues ? realm._mapPrototype! : realm._setPrototype!, map.Table.HasValues)
                    );
                    var entries = new List<(JsValue, JsValue)>();
                    var cursor = new TableCursor(map.Table);
                    while (cursor.MoveNext(out JsValue key, out JsValue value))
                        entries.Add((key, value));
                    foreach ((JsValue key, JsValue value) in entries)
                        copy.Table.Set(Clone(key), map.Table.HasValues ? Clone(value) : JsValue.Undefined);
                    return copy;
                }
                case JsDate date:
                    return Known(source, new JsDate(realm._datePrototype!, date.Time));
                case JsRegExp regExp:
                    return Known(source, realm.CreateRegExp(regExp.Source, regExp.Flags));
                case JsFunction:
                    throw realm.DataCloneError($"{refusal}{FunctionText(source.AsValue())} could not be cloned.");
                case JsPrimitiveObject:
                    throw realm.DataCloneError($"{refusal}{Operations.Describe(source.AsValue())} could not be cloned.");
            }
            if (source.GetType() != typeof(JsObject))
                throw realm.DataCloneError($"{refusal}{Operations.Describe(source.AsValue())} could not be cloned.");
            JsObject plain = Known(source, new JsObject(realm.ObjectPrototype));
            CopyProperties(source, plain);
            return plain;
        }

        private void CopyProperties(JsObject source, JsObject copy)
        {
            foreach (string name in EnumerableStringKeys(source))
            {
                // A getter before it may have deleted it.
                if (source.TryGetOwnProperty(name, out _))
                    copy.CreateDataProperty(name, Clone(source.Get(name)));
            }
        }

        private JsError CopyError(JsError error)
        {
            JsValue name = error.Get("name");
            ErrorType type = name.IsString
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
                : ErrorType.Error;
            JsError copy = Known(error, new JsError(realm.ErrorPrototype(type)) { Position = error.Position });
            realm.AddStackTo(copy);
            if (error.TryGetOwnProperty("message", out PropertyDescriptor message))
            {
                JsValue text = message.IsAccessor ? error.Get("message") : message.Value;
                copy.Add("message", Operations.ToString(realm, text), PropertyFlags.Hidden);
            }
            if (error.HasOwnProperty("cause"))
                copy.Add("cause", Clone(error.Get("cause")), PropertyFlags.Hidden);
            return copy;
        }
    }
}

/// <summary>JSON.parse's reader: values nest through a stack of open containers, never through recursion.</summary>
internal sealed class JsonParser(Realm realm, string text)
{
    // An open container: its frame, its list or object, and its place on the stack.
    private const int OpenBytes = 96;

    private const string UnexpectedEnd = "Unexpected end of JSON input";

    private int _position;

    private sealed class Open
    {
        public JsObject? Object;
        public List<JsValue>? Items;
        public string Key = "";
    }

    public JsValue Parse()
    {
        var stack = new List<Open>();
        while (true)
        {
            SkipWhiteSpace();
            JsValue value;
            char c = Peek();
            if (c == '{')
            {
                _position++;
                SkipWhiteSpace();
                if (TryTake('}'))
                    value = new JsObject(realm.ObjectPrototype).AsValue();
                else
                {
                    Heap.Allocate(OpenBytes);
                    var open = new Open { Object = new JsObject(realm.ObjectPrototype) };
                    open.Key = PropertyName("Expected property name or '}' in JSON");
                    stack.Add(open);
                    continue;
                }
            }
            else if (c == '[')
            {
                _position++;
                SkipWhiteSpace();
                if (TryTake(']'))
                    value = new JsArray(realm.ArrayPrototype).AsValue();
                else
                {
                    Heap.Allocate(OpenBytes);
                    stack.Add(new Open { Items = [] });
                    continue;
                }
            }
            else
                value = Primitive();
            Heap.Step();
            // Puts the value in the containers it ends, innermost first.
            while (true)
            {
                if (stack.Count == 0)
                {
                    SkipWhiteSpace();
                    if (_position < text.Length)
                        throw Error($"Unexpected non-whitespace character after JSON{At(_position)}");
                    return value;
                }
                Open top = stack[^1];
                SkipWhiteSpace();
                if (top.Object is { } obj)
                {
                    obj.CreateDataProperty(top.Key, value);
                    if (TryTake(','))
                    {
                        SkipWhiteSpace();
                        top.Key = PropertyName("Expected double-quoted property name in JSON");
                        break;
                    }
                    if (!TryTake('}'))
                        throw Expected("Expected ',' or '}' after property value in JSON");
                    value = obj.AsValue();
                }
                else
                {
                    Heap.Allocate(Heap.ValueBytes);
                    top.Items!.Add(value);
                    if (TryTake(','))
                        break;
                    if (!TryTake(']'))
                        throw Expected("Expected ',' or ']' after array element in JSON");
                    value = new JsArray(realm.ArrayPrototype, [.. top.Items]).AsValue();
                }
                stack.RemoveAt(stack.Count - 1);
            }
        }
    }

    private string PropertyName(string expected)
    {
        if (_position >= text.Length || text[_position] != '"')
            throw Expected(expected);
        string name = StringLiteral();
        SkipWhiteSpace();
        if (!TryTake(':'))
            throw Expected("Expected ':' after property name in JSON");
        return name;
    }

    private JsValue Primitive()
    {
        char c = Peek();
        if (c == '"')
            return StringLiteral();
        if (c == '-' || char.IsAsciiDigit(c))
            return Number();
        foreach (
            (string word, JsValue value) in (ReadOnlySpan<(string, JsValue)>)
                [("true", true), ("false", false), ("null", JsValue.Null)]
        )
        {
            if (c != word[0])
                continue;
            int same = text.AsSpan(_position).CommonPrefixLength(word);
            // The character that is not the word's is the one shown.
            _position += same;
            return same == word.Length ? value : throw Error(UnexpectedToken());
        }
        throw Error(UnexpectedToken());
    }

    private JsValue Number()
    {
        int start = _position;
        TryTake('-');
        if (!TryTake('0'))
        {
            if (_position >= text.Length || !char.IsAsciiDigit(text[_position]))
                throw Error($"No number after minus sign in JSON{At(_position)}");
            while (_position < text.Length && char.IsAsciiDigit(text[_position]))
                _position++;
        }
        else if (_position < text.Length && char.IsAsciiDigit(text[_position]))
            throw Error($"Unexpected number in JSON{At(_position)}");
        if (TryTake('.'))
        {
            if (_position >= text.Length || !char.IsAsciiDigit(text[_position]))
                throw Error($"Unterminated fractional number in JSON{At(_position)}");
            while (_position < text.Length && char.IsAsciiDigit(text[_position]))
                _position++;
        }
        if (_position < text.Length && text[_position] is 'e' or 'E')
        {
            _position++;
            if (_position < text.Length && text[_position] is '+' or '-')
                _position++;
            if (_position >= text.Length || !char.IsAsciiDigit(text[_position]))
                throw Error($"Exponent part is missing a number in JSON{At(_position)}");
            while (_position < text.Length && char.IsAsciiDigit(text[_position]))
                _position++;
        }
        return double.Parse(
            text.AsSpan(start, _position - start),
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
            CultureInfo.InvariantCulture
        );
    }

    private string StringLiteral()
    {
        _position++;
        var result = new StringBuilder();
        while (true)
        {
            if (_position >= text.Length)
                throw Error($"Unterminated string in JSON{At(_position)}");
            char c = text[_position];
            if (c == '"')
            {
                _position++;
                break;
            }
            if (c < ' ')
                throw Error($"Bad control character in string literal in JSON{At(_position)}");
            if (c != '\\')
            {
                int run = _position;
                while (_position < text.Length && text[_position] is not ('"' or '\\') && text[_position] >= ' ')
                    Heap.Pace(_position++);
                result.Append(text, run, _position - run);
                continue;
            }
            if (_position + 1 >= text.Length)
                throw Error(UnexpectedEnd);
            char escape = text[_position + 1];
            _position += 2;
            switch (escape)
            {
                case '"' or '\\' or '/':
                    result.Append(escape);
                    break;
                case 'b':
                    result.Append('\b');
                    break;
                case 'f':
                    result.Append('\f');
                    break;
                case 'n':
                    result.Append('\n');
                    break;
                case 'r':
                    result.Append('\r');
                    break;
                case 't':
                    result.Append('\t');
                    break;
                case 'u':
                    if (
                        _position + 4 > text.Length
                        || !int.TryParse(
                            text.AsSpan(_position, 4),
                            NumberStyles.AllowHexSpecifier,
                            CultureInfo.InvariantCulture,
                            out int unit
                        )
                    )
                        throw Error($"Bad Unicode escape in JSON{At(FirstNotHex())}");
                    result.Append((char)unit);
                    _position += 4;
                    break;
                default:
                    throw Error($"Bad escaped character in JSON{At(_position - 1)}");
            }
        }
        Heap.Allocate(Heap.StringBytes(result.Length));
        return result.ToString();
    }

    private void SkipWhiteSpace()
    {
        while (_position < text.Length && text[_position] is ' ' or '\t' or '\n' or '\r')
            Heap.Pace(_position++);
    }

    private char Peek()
    {
        if (_position >= text.Length)
            throw Error(UnexpectedEnd);
        return text[_position];
    }

    private bool TryTake(char c)
    {
        if (_position < text.Length && text[_position] == c)
        {
            _position++;
            return true;
        }
        return false;
    }

    private int FirstNotHex()
    {
        int at = _position;
        while (at < text.Length && char.IsAsciiHexDigit(text[at]))
            at++;
        return at;
    }

    private JsException Expected(string message) => Error(message + At(_position));

    // V8's texts: values a page often parses by mistake are named, and a long text is shown around the character.
    private string UnexpectedToken()
    {
        const int Around = 10;
        if (_position >= text.Length)
            return UnexpectedEnd;
        if (text[_position] is '"' or '-' or (>= '0' and <= '9'))
            return $"Unexpected {(text[_position] == '"' ? "string" : "number")} in JSON{At(_position)}";
        if (text is "NaN" or "Infinity" or "undefined" or "[object Object]")
            return $"\"{text}\" is not valid JSON";
        bool whole = text.Length <= 2 * Around;
        int start = whole || _position < Around ? 0 : _position - Around;
        int end = whole || _position >= text.Length - Around ? text.Length : _position + Around;
        string before = start > 0 ? "..." : "";
        string after = end < text.Length ? "..." : "";
        return $"Unexpected token '{text[_position]}', {before}\"{text.AsSpan(start, end - start)}\"{after} is not valid JSON";
    }

    private string At(int position)
    {
        int line = 1;
        int column = 1;
        for (int i = 0; i < position && i < text.Length; i++)
        {
            Heap.Pace(i);
            if (text[i] == '\n')
            {
                line++;
                column = 1;
            }
            else
                column++;
        }
        return $" at position {position} (line {line} column {column})";
    }

    private static JsException Error(string message) => JsException.Syntax(message);
}
