using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Darkraise.Imaging;

namespace Darkraise.Models.Comparing;

/// <summary>
/// One value of a JSON file with its place in the file (<c>views.left.fill[0]</c>). Every read refuses a wrong kind or
/// range with a <see cref="MalformedFileException"/> that names the place and what is allowed there.
/// </summary>
internal readonly struct FileNode
{
    private readonly JsonElement _element;
    private readonly string _place;

    // Which entry of the list at that place it is, or -1 for the value there. A list may have millions, so the text is made
    // only when it is asked for.
    private readonly int _index;

    private FileNode(JsonElement element, string place, int index = -1)
    {
        _element = element;
        _place = place;
        _index = index;
    }

    /// <summary>Where the value lies; empty for the file's root.</summary>
    public string Place => _index < 0 ? _place : $"{_place}[{_index}]";

    public bool IsObject => _element.ValueKind == JsonValueKind.Object;

    public bool IsArray => _element.ValueKind == JsonValueKind.Array;

    public bool IsText => _element.ValueKind == JsonValueKind.String;

    public bool IsNumber => _element.ValueKind == JsonValueKind.Number;

    /// <summary>Whether it is a list of numbers alone.</summary>
    public bool IsRowOfNumbers
    {
        get
        {
            if (!IsArray)
                return false;
            foreach (JsonElement item in _element.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Number)
                    return false;
            }

            return true;
        }
    }

    public bool IsNull => _element.ValueKind == JsonValueKind.Null;

    /// <summary>The key of the member this value belongs to, or the last part of its place.</summary>
    public string Key => Place[(Place.LastIndexOf('.') + 1)..];

    /// <summary>Whether it is a list, where a file may also say something else.</summary>
    public bool IsList => _element.ValueKind == JsonValueKind.Array;

    /// <summary>Parses a file; the document must outlive the nodes.</summary>
    /// <param name="utf8">The file.</param>
    /// <param name="maxDepth">The deepest nesting allowed.</param>
    public static JsonDocument Parse(ReadOnlyMemory<byte> utf8, int maxDepth)
    {
        if (utf8.Span.StartsWith("\uFEFF"u8))
            utf8 = utf8[3..];
        try
        {
            return JsonDocument.Parse(utf8, new JsonDocumentOptions { MaxDepth = maxDepth, AllowDuplicateProperties = false });
        }
        catch (JsonException error)
        {
            string place = error.LineNumber is long line ? $"line {line + 1}: " : "";
            throw new MalformedFileException($"{place}this is not valid JSON: {error.Message}", error);
        }
        catch (InvalidOperationException error)
        {
            // The search for keys given twice reads their escapes, and a lone surrogate is no text.
            throw new MalformedFileException($"this is not valid JSON: a key is not valid Unicode: {error.Message}", error);
        }
    }

    public static FileNode Root(JsonDocument document) => new(document.RootElement, "");

    /// <summary>The refusal of this value, with its place in front.</summary>
    public MalformedFileException Refuse(string message) => new(Place.Length == 0 ? message : $"{Place}: {message}");

    /// <summary>The member <paramref name="key"/>, which has to be there.</summary>
    public FileNode Need(string key) => Find(key) ?? throw Refuse($"'{key}' is missing");

    /// <summary>The member <paramref name="key"/>, or null when it is not there.</summary>
    public FileNode? Find(string key)
    {
        if (!IsObject)
            throw Refuse("an object { } is expected here");
        return _element.TryGetProperty(key, out JsonElement value) ? new FileNode(value, Under(key)) : null;
    }

    /// <summary>The object's members in the order of the file.</summary>
    public IEnumerable<(string Key, FileNode Value)> Members()
    {
        if (!IsObject)
            throw Refuse("an object { } is expected here");
        return Read(this);

        static IEnumerable<(string, FileNode)> Read(FileNode owner)
        {
            foreach (JsonProperty member in owner._element.EnumerateObject())
            {
                string key = owner.Unicode(member, static m => m.Name);
                yield return (key, new FileNode(member.Value, owner.Under(key)));
            }
        }
    }

    /// <summary>The array's length and items; more than <paramref name="most"/> are refused.</summary>
    public FileNode[] Items(int most, int least = 0)
    {
        if (!IsArray)
            throw Refuse("a list [ ] is expected here");
        int count = _element.GetArrayLength();
        if (count < least || count > most)
            throw Refuse($"the list has {count} entries, allowed are {least} to {most}");
        var items = new FileNode[count];
        int i = 0;
        foreach (FileNode item in Each())
            items[i++] = item;
        return items;
    }

    /// <summary>The entries of a list of any length, one after the other, so that none is held.</summary>
    public IEnumerable<FileNode> Each()
    {
        string place = Place;
        int i = 0;
        foreach (JsonElement item in _element.EnumerateArray())
            yield return new FileNode(item, place, i++);
    }

    public double Number(double least, double most)
    {
        if (_element.ValueKind != JsonValueKind.Number)
            throw Refuse($"a number is expected here, from {Text(least)} to {Text(most)}");
        double value = _element.TryGetDouble(out double read) ? read : double.NaN;
        if (!(value >= least && value <= most))
            throw Refuse($"{Cut(_element.GetRawText())} is out of range, allowed is {Text(least)} to {Text(most)}");
        return value + 0.0; // -0 becomes 0, so equal files stay equal
    }

    /// <summary>The place of an item of this list, for a refusal that names it.</summary>
    public FileNode At(int index) => new(_element, Place, index);

    /// <summary>
    /// A row of numbers in single precision: a list, or base64 of little-endian 32-bit values. More than
    /// <paramref name="most"/>, or one farther from 0 than <paramref name="largest"/>, are refused.
    /// </summary>
    public float[] Singles(long most, float largest, CancellationToken cancellationToken) =>
        Row<float>(most, -largest, largest, cancellationToken);

    /// <summary>A row of whole numbers, written as one of <see cref="Singles"/> is.</summary>
    public int[] Wholes(long most, int least, int greatest, CancellationToken cancellationToken) =>
        Row<int>(most, least, greatest, cancellationToken);

    private T[] Row<T>(long most, T least, T greatest, CancellationToken cancellationToken)
        where T : unmanaged, INumber<T>
    {
        T[] values;
        if (IsText)
        {
            if (!BitConverter.IsLittleEndian)
                throw new PlatformNotSupportedException("Base64 rows of numbers are read on little-endian hosts only.");
            // Decoded, the text takes three quarters of what it took in the file.
            if (Unicode(_element, static e => e.TryGetBytesFromBase64(out byte[]? read) ? read : null) is not { } bytes)
                throw Refuse("this text is no base64; a list [ ] of numbers or base64 of 32-bit values is expected here");
            if (bytes.Length % 4 != 0)
                throw Refuse($"base64 of 32-bit values has 4 bytes for each, here are {bytes.Length} bytes");
            CheckCount(bytes.Length / 4, most);
            values = MemoryMarshal.Cast<byte, T>(bytes).ToArray();
        }
        else if (IsArray)
        {
            CheckCount(_element.GetArrayLength(), most);
            values = new T[_element.GetArrayLength()];
            int next = 0;
            foreach (JsonElement item in _element.EnumerateArray())
            {
                if ((next & 0xFFFF) == 0)
                    cancellationToken.ThrowIfCancellationRequested();
                double value = item.ValueKind == JsonValueKind.Number && item.TryGetDouble(out double read) ? read : double.NaN;
                if (!(value >= double.CreateChecked(least) && value <= double.CreateChecked(greatest)))
                    throw At(next).Refuse(Range("a number"));
                values[next] = T.CreateSaturating(value);
                if (typeof(T) == typeof(int) && double.CreateChecked(values[next]) != value)
                    throw At(next).Refuse(Range("a whole number"));
                next++;
            }
        }
        else
        {
            throw Refuse("a list [ ] of numbers or base64 of 32-bit values is expected here");
        }

        for (int i = 0; i < values.Length; i++)
        {
            if ((i & 0xFFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            if (!(values[i] >= least && values[i] <= greatest))
                throw At(i).Refuse(Range("a number"));
        }

        return values;

        string Range(string what) =>
            string.Create(CultureInfo.InvariantCulture, $"{what} from {least} to {greatest} is expected here");
    }

    private void CheckCount(int count, long most)
    {
        if (count > most)
            throw new ModelLimitExceededException($"{Place}: {count} numbers, allowed are {most}");
    }

    /// <summary>
    /// The key of a member that has to be a number, such as the row <c>"225"</c> of a table, to a millionth: nearer keys
    /// are the same place, because a curve through both would have no slope a number can hold.
    /// </summary>
    /// <param name="key">The key as <see cref="Members"/> gave it.</param>
    /// <param name="what">What the number is, for the refusal.</param>
    /// <param name="least">The least allowed.</param>
    /// <param name="most">The most allowed.</param>
    public double KeyNumber(string key, string what, double least, double most) =>
        ParseKey(key) is double number && number >= least && number <= most
            ? Math.Round(number, 6) + 0.0
            : throw Refuse(
                $"the key has to be {what}, a number from {Text(least)} to {Text(most)}, such as \"{Text(Math.Clamp(100, least, most))}\""
            );

    public bool Flag() =>
        _element.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw Refuse("true or false is expected here"),
        };

    /// <summary>How many numbers were typed in this value, keys that are numbers included.</summary>
    public int CountNumbers() => Count(_element);

    /// <summary>
    /// Whether it is a text that begins with the letter or with an escape, which may be that letter: told without reading the
    /// text, which may be a whole mesh in base64.
    /// </summary>
    public bool MayBeginWith(char letter) =>
        IsText && JsonMarshal.GetRawUtf8Value(_element) is [_, var first, ..] && (first == letter || first == '\\');

    /// <summary>Writes it as it was read.</summary>
    public void WriteTo(Utf8JsonWriter writer) =>
        Unicode(
            _element,
            element =>
            {
                element.WriteTo(writer);
                return true;
            }
        );

    public string String()
    {
        if (!IsText)
            throw Refuse("a text \"\" is expected here");
        return Unicode(_element, static e => e.GetString()!);
    }

    /// <summary>Refuses a member that is none of <paramref name="known"/>, naming the nearest one.</summary>
    public void Allow(params ReadOnlySpan<string> known)
    {
        foreach ((string key, FileNode value) in Members())
            if (!known.Contains(key))
                throw value.UnknownKey(known);
    }

    /// <summary>The refusal of this member's key.</summary>
    public MalformedFileException UnknownKey(ReadOnlySpan<string> known) =>
        Refuse($"this key is not known; the nearest is '{Nearest(Key, known)}'");

    /// <summary>The candidate that takes the fewest changed letters, cut when it is long: it stands in a refusal.</summary>
    public static string Nearest(string word, ReadOnlySpan<string> candidates)
    {
        string nearest = "";
        int best = int.MaxValue;
        foreach (string candidate in candidates)
        {
            int distance = Distance(Cut(word), candidate);
            if (distance < best)
                (best, nearest) = (distance, candidate);
        }

        return Cut(nearest);
    }

    private static int Count(JsonElement element)
    {
        int count = element.ValueKind == JsonValueKind.Number ? 1 : 0;
        if (element.ValueKind == JsonValueKind.Array)
            foreach (JsonElement item in element.EnumerateArray())
                count += Count(item);
        if (element.ValueKind == JsonValueKind.Object)
            foreach (JsonProperty member in element.EnumerateObject())
                count += Count(member.Value) + (IsNumberKey(member) ? 1 : 0);
        return count;
    }

    /// <summary>Whether a key is a number. One that is no Unicode is none; whoever reads its member refuses it at its place.</summary>
    private static bool IsNumberKey(JsonProperty member)
    {
        try
        {
            return ParseKey(member.Name) is not null;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static double? ParseKey(string key) =>
        double.TryParse(
            key,
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture,
            out double value
        )
            ? value
            : null;

    private static string Text(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);

    public static string Cut(string text) => text.Length <= 40 ? text : text[..40] + "…";

    private string Under(string key) => Place.Length == 0 ? Cut(key) : $"{Place}.{Cut(key)}";

    /// <summary>Reads a text whose escapes may be no Unicode (a lone surrogate).</summary>
    private TResult Unicode<T, TResult>(T source, Func<T, TResult> read)
    {
        try
        {
            return read(source);
        }
        catch (InvalidOperationException)
        {
            throw Refuse("the text is not valid Unicode");
        }
    }

    /// <summary>How many letters have to be added, dropped or changed to get from one word to the other.</summary>
    private static int Distance(string a, string b)
    {
        int[] row = [.. Enumerable.Range(0, b.Length + 1)];
        for (int i = 1; i <= a.Length; i++)
        {
            int diagonal = row[0];
            row[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int changed = diagonal + (char.ToLowerInvariant(a[i - 1]) == char.ToLowerInvariant(b[j - 1]) ? 0 : 1);
                diagonal = row[j];
                row[j] = Math.Min(changed, Math.Min(row[j], row[j - 1]) + 1);
            }
        }

        return row[^1];
    }
}
