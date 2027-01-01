using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Building;

/// <summary>
/// The values a parts file or a mesh file names under <c>named</c>. A text elsewhere that begins with <c>=</c> is a sum of them; it
/// is worked out before the reader looks at the file, which then holds the number as if it had been typed.
/// </summary>
[Experimental("DRMODEL001")]
internal sealed class NamedValues
{
    public const string Key = "named";
    private const string Seed = "seed";
    private const string Any = "any";

    private const int MostNames = 256;
    private const int LongestName = 40;
    private const int LongestText = 200;
    private const int MostBrackets = 16;

    // Past any number a file may hold, and far from the end of what a sum can hold.
    private const double Largest = 1e15;

    public static readonly FormatKey FileKey = new(
        Key,
        """{ "wide": 20, "half": "=wide/2", … }""",
        "Names for numbers and texts, for the whole file to use: elsewhere a text that begins with = is a sum of them, such as \"=-wide/2+3\". The page named explains it, and chance."
    );

    public static readonly FormatPage Page = new(
        Key,
        "Values that have a name, so that one change moves everything that hangs on it. Elsewhere in the file a text that begins with = is worked out before the figure is built, and counts as the number typed there: \"rows\": { \"=top+12\": [\"=-wide\", \"=wide\", \"=-wide*0.7\", 14] }. A key that is a number may be one too. A name for a text stands alone, as in \"colour\": \"=cloth\". A name is used by those that stand after it. A file without named has no sums. dlender build with --set wide=26 takes another value for a name and leaves the file as it is; --variant slim:wide=14 --variant broad:wide=26 builds several in one call, and --seeds 1-8 one for each of eight seeds. dlender look and compare read the views of the file with the values typed in it.",
        [
            new(
                "any name",
                "a number, a text, or a sum",
                "1 to 40 letters a to z, digits and _, no digit first; up to 256 names, and texts of up to 200 characters."
            ),
            new(
                Seed,
                "a whole number, 0 to 1000000; 1 when missing",
                "What chance starts from: the same seed gives the same figure on every computer, another one another. It is always there, also for the parts that have a seed of their own: \"seed\": \"=seed\"."
            ),
        ],
        """
        "named": { "wide": 20, "high": 80, "cloth": "#5A78B8", "seed": 3, "lean": "=any(-4, 4)" },
        "parts": [
          { "name": "bag", "shape": "loft", "colour": "=cloth", "steps": 8,
            "rows": { "=200-high": ["=lean-wide/2", "=lean+wide/2", -6, 6], "200": ["=-wide", "=wide", -12, 12] },
            "modifiers": [{ "kind": "folds", "every": 12, "run": [1, 0, 0], "depth": 1, "seed": "=seed" }] }]
        """
    )
    {
        InnerTitle = "What a sum is made of, up to 200 characters",
        Inner =
        [
            new("+ - * /", "=wide*2-3", "Numbers and names, * and / before + and -."),
            new("( )", "=(wide+3)/2", "Brackets, up to 16 in each other."),
            new(
                "any(a, b)",
                "\"=any(0.9, 1.1)\"",
                "In named alone: a number between the two, by the seed and the name it is for. Another name added moves no other one's."
            ),
        ],
    };

    private readonly Dictionary<string, Value> _values = [];
    private readonly HashSet<string> _names = [];
    private int _seed = 1;
    private bool _usesSeed;

    private NamedValues() { }

    /// <summary>Parses a file and works out its sums; one without <c>named</c> is parsed as it is.</summary>
    /// <param name="utf8">The file.</param>
    /// <param name="maxDepth">The deepest nesting allowed.</param>
    /// <param name="maxBytes">The most bytes the file may have, also with its sums worked out.</param>
    /// <param name="set">Values that take the place of those in the file, by their names.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The file without <c>named</c>, for the caller to dispose, and whether another seed could change it.</returns>
    public static (JsonDocument Document, bool UsesSeed) Parse(
        ReadOnlyMemory<byte> utf8,
        int maxDepth,
        long maxBytes,
        IReadOnlyDictionary<string, string>? set,
        CancellationToken cancellationToken
    )
    {
        JsonDocument typed = FileNode.Parse(utf8, maxDepth);
        bool isPassedOn = false;
        try
        {
            FileNode root = FileNode.Root(typed);
            if (!root.IsObject || root.Find(Key) is not FileNode named)
            {
                if (set?.Keys.FirstOrDefault(name => name != Seed) is string unknown)
                    throw new MalformedFileException($"the file has no '{Key}', so there is no '{FileNode.Cut(unknown)}' to set");
                isPassedOn = true;
                return (typed, false);
            }

            var values = new NamedValues();
            values.Read(named, set ?? new Dictionary<string, string>());
            var bytes = new ArrayBufferWriter<byte>(utf8.Length);
            // The texts are no part of a web page, and escapes would make the file longer than it was.
            var options = new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
            using (var writer = new Utf8JsonWriter(bytes, options))
                values.Write(root, new Output(writer, maxBytes, cancellationToken), isRoot: true);
            return (FileNode.Parse(bytes.WrittenMemory, maxDepth), values._usesSeed);
        }
        finally
        {
            if (!isPassedOn)
                typed.Dispose();
        }
    }

    private void Read(FileNode named, IReadOnlyDictionary<string, string> set)
    {
        // Counted before any is kept: a file may hold millions.
        int count = named.Members().Count();
        if (count > MostNames)
            throw named.Refuse($"here are {count} names, allowed are {MostNames}");
        (string Name, FileNode Node)[] entries = [.. named.Members()];
        foreach ((string name, FileNode node) in entries)
        {
            CheckName(name, node);
            _names.Add(name);
        }

        foreach (string name in set.Keys)
        {
            if (name != Seed && !_names.Contains(name))
                throw named.Refuse(
                    $"there is no name '{FileNode.Cut(name)}' to set; the nearest is '{FileNode.Nearest(name, [.. _names, Seed])}'"
                );
        }

        // Chance hangs on it wherever it stands, so it comes first and is no sum.
        _seed = set.TryGetValue(Seed, out string? given) ? ReadSeed(given) : Dice.Seed.Read(named) ?? 1;
        _values[Seed] = new Value(_seed);
        foreach ((string name, FileNode node) in entries)
        {
            if (name != Seed)
                _values[name] = set.TryGetValue(name, out string? other) ? ReadSet(name, node, other) : ReadTyped(name, node);
        }
    }

    private static void CheckName(string name, FileNode node)
    {
        if (name == Any)
            throw node.Refuse($"'{Any}' is the word for chance, and no name");
        if (name.Length is 0 or > LongestName || char.IsAsciiDigit(name[0]) || !name.All(IsOfName))
            throw node.Refuse($"a name has 1 to {LongestName} letters a to z, digits and _, and begins with no digit");
    }

    private static bool IsOfName(char letter) => char.IsAsciiLetterOrDigit(letter) || letter == '_';

    private static int ReadSeed(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int seed) && seed <= Dice.MostSeed
            ? seed
            : throw new MalformedFileException(
                $"{Key}.{Seed}: a whole number from 0 to {Dice.MostSeed} is expected here, not '{FileNode.Cut(text)}'"
            );

    private Value ReadTyped(string name, FileNode node)
    {
        if (node.IsNumber)
            return new Value(node.Number(-Largest, Largest));
        if (!node.IsText)
            throw node.Refuse("a number or a text is expected here");
        return ReadText(name, node, node.String());
    }

    /// <summary>A value given from outside. Where the file has a number it has to be one, and where it has a text it is one.</summary>
    private Value ReadSet(string name, FileNode node, string text)
    {
        bool isText = node.IsText && !IsSum(node.String());
        if (isText || IsSum(text))
            return ReadText(name, node, text);
        const NumberStyles Styles = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent;
        if (double.TryParse(text, Styles, CultureInfo.InvariantCulture, out double number) && Math.Abs(number) <= Largest)
            return new Value(number + 0.0);
        if (node.IsNumber)
            throw node.Refuse($"'{FileNode.Cut(text)}' is no number from -1e15 to 1e15, and the file has a number here");
        return ReadText(name, node, text);
    }

    private Value ReadText(string name, FileNode node, string text)
    {
        CheckLength(node, text);
        return IsSum(text) ? new Sum(this, node, text, name).Read() : new Value(0, text);
    }

    private static void CheckLength(FileNode node, string text)
    {
        if (text.Length > LongestText)
            throw node.Refuse($"the text has {text.Length} characters, allowed are {LongestText}");
    }

    private static bool IsSum(string text) => text.StartsWith('=');

    /// <summary>Writes a value of the file with every sum in it worked out.</summary>
    private void Write(FileNode node, Output output, bool isRoot = false)
    {
        output.CancellationToken.ThrowIfCancellationRequested();
        if (node.IsObject)
        {
            WriteObject(node, output, isRoot);
        }
        else if (node.IsArray && !node.IsRowOfNumbers)
        {
            output.Writer.WriteStartArray();
            foreach (FileNode item in node.Each())
                Write(item, output);
            output.Writer.WriteEndArray();
        }
        else if (node.MayBeginWith('=') && node.String() is string text && IsSum(text))
        {
            CheckLength(node, text);
            Value value = new Sum(this, node, text, null).Read();
            if (value.Text is null)
                output.Writer.WriteNumberValue(value.Typed);
            else
                output.Writer.WriteStringValue(value.Text);
        }
        else
        {
            node.WriteTo(output.Writer);
        }

        if (output.Writer.BytesCommitted + output.Writer.BytesPending > output.MaxBytes)
            throw new ModelLimitExceededException(
                $"{node.Place}: up to here the file has more than {output.MaxBytes} bytes with its sums worked out"
            );
    }

    private void WriteObject(FileNode node, Output output, bool isRoot)
    {
        output.Writer.WriteStartObject();
        var keys = new HashSet<string>();
        foreach ((string typed, FileNode value) in node.Members())
        {
            if (isRoot && typed == Key)
                continue;
            string key = IsSum(typed) ? WorkOutKey(typed, value) : typed;
            if (!keys.Add(key))
                throw value.Refuse($"this key is there twice: a sum comes out as {FileNode.Cut(key)}");
            output.Writer.WritePropertyName(key);
            Write(value, output);
        }

        output.Writer.WriteEndObject();
    }

    private string WorkOutKey(string typed, FileNode node)
    {
        CheckLength(node, typed);
        Value value = new Sum(this, node, typed, null).Read();
        if (value.Text is not null)
            throw node.Refuse("the key has to come out as a number, and this name is a text");
        // To a millionth, as the readers take keys, and never with an exponent, which none of them reads.
        return (Math.Round(value.Typed, 6) + 0.0).ToString("0.######", CultureInfo.InvariantCulture);
    }

    /// <summary>Where the file goes, and what holds it.</summary>
    private readonly record struct Output(Utf8JsonWriter Writer, long MaxBytes, CancellationToken CancellationToken);

    /// <summary>What a name stands for: a number, or a text when there is one.</summary>
    /// <param name="Number">The number.</param>
    /// <param name="Text">The text, or null.</param>
    /// <param name="IsWorkedOut">Whether the number is a result and was typed nowhere.</param>
    private readonly record struct Value(double Number, string? Text = null, bool IsWorkedOut = false)
    {
        /// <summary>
        /// The number as somebody would type it: a result to 15 digits, so that 0.1 + 0.2 is 0.3 and 1 / 3 * 3 is a whole number.
        /// </summary>
        public double Typed =>
            IsWorkedOut
                ? double.Parse(Number.ToString("G15", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)
                : Number;
    }

    /// <summary>Reads one sum, from left to right.</summary>
    /// <param name="named">The names it may use.</param>
    /// <param name="node">Where it stands.</param>
    /// <param name="text">The sum with the sign before it.</param>
    /// <param name="name">The name it is for, or null outside <c>named</c>, where there is no chance.</param>
    private sealed class Sum(NamedValues named, FileNode node, string text, string? name)
    {
        private int _at = 1;
        private int _brackets;
        private bool _isWorkedOut;
        private Dice? _dice;

        public Value Read()
        {
            string alone = text[1..].Trim(' ');
            if (alone.Length > 0 && alone != Any && !char.IsAsciiDigit(alone[0]) && alone.All(IsOfName))
                return Find(alone);
            double number = Add();
            if (_at < text.Length)
                throw CannotStand();
            var value = new Value(Finite(number), IsWorkedOut: _isWorkedOut);
            // The largest numbers come out as none once they are written to 15 digits.
            Finite(value.Typed);
            return value;
        }

        private double Add()
        {
            double sum = Multiply();
            while (true)
            {
                if (Take('+'))
                    sum = Result(sum + Multiply());
                else if (Take('-'))
                    sum = Result(sum - Multiply());
                else
                    return sum;
            }
        }

        private double Multiply()
        {
            double product = Signed();
            while (true)
            {
                if (Take('*'))
                {
                    product = Result(product * Signed());
                }
                else if (Take('/'))
                {
                    double by = Signed();
                    product = by == 0 ? throw node.Refuse("it divides by 0") : Result(product / by);
                }
                else
                {
                    return product;
                }
            }
        }

        private double Signed()
        {
            bool isLess = false;
            while (true)
            {
                if (Take('-'))
                    isLess = !isLess;
                else if (!Take('+'))
                    break;
            }

            double value = One();
            return isLess ? 0 - value : value;
        }

        private double One()
        {
            if (Take('('))
            {
                double inner = InBrackets(Add);
                Need(')');
                return inner;
            }

            if (_at == text.Length)
                throw node.Refuse("it ends where a number or a name is expected");
            if (IsDigit(_at) || (text[_at] == '.' && IsDigit(_at + 1)))
                return Number();
            int start = _at;
            while (_at < text.Length && IsOfName(text[_at]))
                _at++;
            if (_at == start)
                throw CannotStand();
            string word = text[start.._at];
            if (word == Any)
                return Draw();
            Value value = Find(word);
            if (value.Text is not null)
                throw node.Refuse($"'{word}' is a text, which can only stand alone: \"={word}\"");
            _isWorkedOut |= value.IsWorkedOut;
            return value.Number;
        }

        private double Number()
        {
            int start = _at;
            Digits();
            if (_at < text.Length && text[_at] == '.' && IsDigit(_at + 1))
            {
                _at++;
                Digits();
            }

            if (_at < text.Length && text[_at] is 'e' or 'E')
            {
                int digits = _at + 1 < text.Length && text[_at + 1] is '+' or '-' ? _at + 2 : _at + 1;
                if (IsDigit(digits))
                {
                    _at = digits;
                    Digits();
                }
            }

            return Finite(double.Parse(text.AsSpan(start, _at - start), CultureInfo.InvariantCulture));

            void Digits()
            {
                while (IsDigit(_at))
                    _at++;
            }
        }

        private double Draw()
        {
            if (name is null)
                throw node.Refuse($"'{Any}' stands in '{Key}' alone: give the number a name there, and use the name here");
            Need('(');
            (double one, double other) = InBrackets(() =>
            {
                double first = Add();
                Need(',');
                return (first, Add());
            });
            Need(')');
            _dice ??= new Dice(Start(named._seed, name));
            named._usesSeed = true;
            double share = (_dice.Next() + 1) / 2;
            return Math.Clamp(Result(one + ((other - one) * share)), Math.Min(one, other), Math.Max(one, other));
        }

        private T InBrackets<T>(Func<T> read)
        {
            if (++_brackets > MostBrackets)
                throw node.Refuse($"there are more than {MostBrackets} brackets in each other");
            T inner = read();
            _brackets--;
            return inner;
        }

        private Value Find(string word)
        {
            if (word == Seed)
                named._usesSeed = true;
            if (named._values.TryGetValue(word, out Value value))
                return value;
            throw node.Refuse(
                named._names.Contains(word)
                    ? $"'{word}' comes later in '{Key}' or is the entry itself: it has to stand before"
                    : $"there is no name '{FileNode.Cut(word)}'; the nearest is '{FileNode.Nearest(word, [.. named._values.Keys.Where(known => known != Seed), Seed])}'"
            );
        }

        /// <summary>Where the dice of a name start: at the FNV-1a of the seed's four bytes and the name.</summary>
        private static int Start(int seed, string name)
        {
            uint hash = 2166136261;
            for (int i = 0; i < 4; i++)
                hash = (hash ^ (byte)(seed >> (8 * i))) * 16777619;
            foreach (char letter in name)
                hash = (hash ^ letter) * 16777619;
            return (int)hash;
        }

        private double Result(double number)
        {
            _isWorkedOut = true;
            return Finite(number) + 0.0; // -0 becomes 0, which is what somebody would type
        }

        private double Finite(double number) => double.IsFinite(number) ? number : throw node.Refuse("it comes out too large");

        private bool IsDigit(int at) => at < text.Length && char.IsAsciiDigit(text[at]);

        /// <summary>Goes past a sign and the blanks round it, when it comes next.</summary>
        private bool Take(char sign)
        {
            SkipBlanks();
            if (_at == text.Length || text[_at] != sign)
                return false;
            _at++;
            SkipBlanks();
            return true;
        }

        private void Need(char sign)
        {
            if (!Take(sign))
                throw node.Refuse(
                    $"'{sign}' is expected, and " + (_at == text.Length ? "it ends" : $"here is '{Rune.GetRuneAt(text, _at)}'")
                );
        }

        private void SkipBlanks()
        {
            while (_at < text.Length && text[_at] == ' ')
                _at++;
        }

        private MalformedFileException CannotStand() => node.Refuse($"'{Rune.GetRuneAt(text, _at)}' cannot stand here");
    }
}
