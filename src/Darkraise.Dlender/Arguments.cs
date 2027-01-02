using System.Globalization;

namespace Darkraise.Dlender;

/// <summary>What stands behind a command: files, pictures (<c>front=a.png</c>) and options, each with a value.</summary>
internal sealed class Arguments
{
    /// <summary>The options that stand alone.</summary>
    private static readonly string[] Flags = ["--strict", "--humanoid"];

    private readonly Dictionary<string, List<string>> _options = [];
    private readonly HashSet<string> _known = [];

    /// <summary>The options that the command has asked for by now.</summary>
    internal IReadOnlyCollection<string> Known => _known;

    /// <summary>The arguments that are neither pictures nor options.</summary>
    public List<string> Files { get; } = [];

    /// <summary>The pictures: view, path and, where it is given, the turn.</summary>
    public List<(string View, string Path, double? Turn)> Pictures { get; } = [];

    /// <summary>What the command was given, as it was typed: its file, or its pictures.</summary>
    public string Input =>
        Files.Count > 0 ? Files[0]
        : Pictures.Count > 0 ? string.Join(' ', Pictures.Select(picture => picture.Path))
        : _options.GetValueOrDefault("--views")?[0] ?? "";

    /// <summary>All that may be a file: files, pictures and the values of every option but one.</summary>
    public IEnumerable<string> PathsBut(string option) =>
        Files
            .Concat(Pictures.Select(picture => picture.Path))
            .Concat(_options.Where(one => one.Key != option).SelectMany(one => one.Value));

    public static Arguments Parse(IEnumerable<string> args)
    {
        var arguments = new Arguments();
        using IEnumerator<string> all = args.GetEnumerator();
        while (all.MoveNext())
        {
            string arg = all.Current;
            int equals = arg.IndexOf('=', StringComparison.Ordinal);
            if (string.IsNullOrWhiteSpace(arg))
                throw new ArgumentsException("an argument is empty: is a variable of the shell not set?");
            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                if (equals < 0)
                    arguments.Files.Add(arg);
                else
                    arguments.Pictures.Add(PictureOf(arg, equals));
                continue;
            }

            string name = equals < 0 ? arg : arg[..equals];
            string value;
            if (Flags.Contains(name))
                value = equals < 0 ? "" : throw new ArgumentsException($"{name} takes no value");
            else if (equals >= 0)
                value = arg[(equals + 1)..];
            else if (all.MoveNext() && !all.Current.StartsWith("--", StringComparison.Ordinal))
                value = all.Current;
            else
                throw new ArgumentsException($"{name} needs a value");
            if (!Flags.Contains(name) && string.IsNullOrWhiteSpace(value))
                throw new ArgumentsException($"the value of {name} is empty: is a variable of the shell not set?");
            if (!arguments._options.TryGetValue(name, out List<string>? values))
                arguments._options.Add(name, values = []);
            values.Add(value);
        }

        return arguments;
    }

    /// <summary>The candidate that takes the fewest changed letters.</summary>
    public static string Nearest(string word, IEnumerable<string> candidates) =>
        candidates.MinBy(candidate => Distance(word, candidate)) ?? "";

    /// <summary>Every value of an option, which may be given more than once.</summary>
    public IReadOnlyList<string> All(string option)
    {
        _known.Add(option);
        return _options.TryGetValue(option, out List<string>? values) ? values : [];
    }

    /// <summary>What <c>--set name=value</c> puts in place of the values a file names, in the order it was typed.</summary>
    public IReadOnlyDictionary<string, string> Set()
    {
        var set = new OrderedDictionary<string, string>();
        foreach (string text in All("--set"))
        {
            int equals = text.IndexOf('=', StringComparison.Ordinal);
            if (equals < 0 || string.IsNullOrWhiteSpace(text[..equals]) || string.IsNullOrWhiteSpace(text[(equals + 1)..]))
                throw new ArgumentsException($"--set is '{text}', expected is <name>=<value>, as wide=0.3");
            if (!set.TryAdd(text[..equals], text[(equals + 1)..]))
                throw new ArgumentsException($"--set gives '{text[..equals]}' twice");
        }

        return set;
    }

    /// <summary>Whether an option that takes no value is given.</summary>
    public bool Flag(string option) => All(option).Count > 0;

    public string? Text(string option)
    {
        IReadOnlyList<string> values = All(option);
        return values.Count > 1
            ? throw new ArgumentsException($"{option} is given twice")
            : (values.Count == 1 ? values[0] : null);
    }

    public double? Number(string option, double least, double most)
    {
        if (Text(option) is not string text)
            return null;
        return NumberOf(text) is double value && value >= least && value <= most
            ? value
            : throw new ArgumentsException(
                string.Create(CultureInfo.InvariantCulture, $"{option} is '{text}', expected is a number from {least} to {most}")
            );
    }

    /// <summary>Reads an area of a view, as <c>front:10,20,30,40</c>: left, top, right and bottom.</summary>
    /// <param name="option">The option it was given for.</param>
    /// <param name="text">The value.</param>
    /// <param name="measures">What the numbers count, for the message.</param>
    public static (string View, double Left, double Top, double Right, double Bottom) AreaOf(
        string option,
        string text,
        string measures
    )
    {
        int colon = text.LastIndexOf(':');
        double?[] numbers = [.. text[(colon + 1)..].Split(',').Select(NumberOf)];
        if (
            colon <= 0
            || numbers is not [double left, double top, double right, double bottom]
            || !(right > left && bottom > top)
            || numbers.Any(number => Math.Abs(number!.Value) > 100_000)
        )
            throw new ArgumentsException($"{option} is '{text}', expected is <view>:<left>,<top>,<right>,<bottom> in {measures}");
        return (text[..colon], left, top, right, bottom);
    }

    /// <summary>Refuses an option no one has asked for; to be called once all were.</summary>
    public void RefuseOthers()
    {
        foreach (string option in _options.Keys)
            if (!_known.Contains(option))
                throw new ArgumentsException($"{option} is no option here; the nearest is '{Nearest(option, _known)}'");
    }

    public static double? NumberOf(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value)
            ? value
            : null;

    private static (string, string, double?) PictureOf(string arg, int equals)
    {
        string view = arg[..equals];
        string path = arg[(equals + 1)..];
        double? turn = null;
        int at = view.IndexOf('@', StringComparison.Ordinal);
        if (at >= 0)
        {
            turn =
                NumberOf(view[(at + 1)..]) is double degrees && Math.Abs(degrees) <= 360
                    ? degrees
                    : throw new ArgumentsException($"'{arg}': behind @ the turn is expected, from -360 to 360 degrees");
            view = view[..at];
        }

        if (view.Length == 0 || string.IsNullOrWhiteSpace(path))
            throw new ArgumentsException($"'{arg}': a picture is given as front=<file>");
        return (view, path, turn);
    }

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
