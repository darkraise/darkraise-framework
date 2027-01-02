using System.Globalization;
using Darkraise.Imaging;

namespace Darkraise.Dlender;

/// <summary>One of several things made of one file in one call.</summary>
/// <param name="Name">What its files and its entry in the answer are called by.</param>
/// <param name="Set">The values that take the place of those the file names, for all and for it alone.</param>
internal sealed record Variant(string Name, IReadOnlyDictionary<string, string> Set);

/// <summary>What <c>--variant</c> and <c>--seeds</c> ask for.</summary>
internal static class Variants
{
    internal const string Option = "--variant";
    internal const string SeedsOption = "--seeds";

    /// <summary>What stands between a variant's name and that of one of its files; no variant can have it in its name.</summary>
    internal const string Parts = "/";
    private const string Seed = "seed";
    private const string Expected = "expected is <name>:<value>=<it>,<value>=<it>, as tall:high=2,wide=0.3";

    /// <summary>The variants asked for, in the order they were typed; none when there is no such option.</summary>
    /// <param name="arguments">What was typed.</param>
    /// <param name="most">How many the command makes in one call.</param>
    /// <exception cref="ArgumentsException">One cannot be read, has the name of another or a name no file can have, or there are too many.</exception>
    public static IReadOnlyList<Variant> Of(Arguments arguments, int most)
    {
        IReadOnlyDictionary<string, string> all = arguments.Set();
        IReadOnlyList<string> typed = arguments.All(Option);
        string? seeds = arguments.Text(SeedsOption);
        if (typed.Count > 0 && seeds is not null)
            throw new ArgumentsException(
                $"{Option} and {SeedsOption} do not go together: give seed to each variant, as a:seed=1"
            );
        if (seeds is not null)
            return OfSeeds(seeds, all, most);
        if (typed.Count > most)
            throw TooMany(typed.Count, most);
        Variant[] variants = [.. typed.Select(text => Read(text, all))];
        // Windows takes two that differ in their case alone for one.
        if (
            variants.GroupBy(one => one.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(same => same.Count() > 1) is
            { } twice
        )
            throw new ArgumentsException($"{Option}: two are called '{twice.Key}', and their files would be the same");
        return variants;
    }

    /// <summary>What each variant was given beside what is set for all, by its name; empty when there are none.</summary>
    public static Dictionary<string, IReadOnlyDictionary<string, string>> Given(
        Arguments arguments,
        IReadOnlyDictionary<string, string> all
    ) =>
        Of(arguments, int.MaxValue)
            .ToDictionary(
                one => one.Name,
                IReadOnlyDictionary<string, string> (one) => new OrderedDictionary<string, string>(one.Set.Except(all))
            );

    /// <summary>Refuses seeds for a file that does not use any: all would come out the same.</summary>
    /// <param name="arguments">What was typed.</param>
    /// <param name="usesSeed">Whether another seed could change the file.</param>
    public static void CheckSeeds(Arguments arguments, bool usesSeed)
    {
        if (arguments.Text(SeedsOption) is not null && !usesSeed)
            throw new ArgumentsException(
                $"{SeedsOption}: nothing in the file hangs on the seed, so all would be the same; \"named\" takes a draw as \"=any(0.9, 1.1)\", and a part's own \"seed\" takes \"=seed\""
            );
    }

    /// <summary>Does something for a variant, and names it in what is refused.</summary>
    public static T In<T>(Variant variant, Func<T> work)
    {
        if (variant.Name.Length == 0)
            return work();
        try
        {
            return work();
        }
        catch (ArgumentsException error)
        {
            throw new ArgumentsException(Named(error));
        }
        catch (FileFormatException error)
        {
            throw new MalformedFileException(Named(error), error);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new IOException(Named(error), error);
        }

        string Named(Exception error) => $"variant {variant.Name}: {error.Message}";
    }

    /// <summary>The files written under a prefix, without it; or with none those that belong to no variant.</summary>
    public static Dictionary<string, string> FilesOf(IReadOnlyDictionary<string, string> written, string prefix) =>
        written
            .Where(file =>
                prefix.Length > 0
                    ? file.Key.StartsWith(prefix, StringComparison.Ordinal)
                    : !file.Key.Contains(Parts, StringComparison.Ordinal)
            )
            .ToDictionary(file => file.Key[prefix.Length..], file => file.Value);

    /// <summary>Says that one is done, in a line of its own that is no part of the answer.</summary>
    public static void Tell(TextWriter progress, int done, int count, string name, double seconds) =>
        progress.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{done} of {count}: {name}, {seconds:0.0} s"));

    private static Variant[] OfSeeds(string text, IReadOnlyDictionary<string, string> all, int most)
    {
        string[] ends = text.Split('-');
        if (
            ends.Length > 2
            || !int.TryParse(ends[0], NumberStyles.None, CultureInfo.InvariantCulture, out int first)
            || !int.TryParse(ends[^1], NumberStyles.None, CultureInfo.InvariantCulture, out int last)
            || last < first
        )
            throw new ArgumentsException($"{SeedsOption} is '{text}', expected is the first and the last, as 1-8");
        if (all.ContainsKey(Seed))
            throw new ArgumentsException($"{SeedsOption} sets seed for each variant, and --set gives it too");
        if (last - first >= most)
            throw TooMany((long)last - first + 1, most);
        return
        [
            .. Enumerable
                .Range(first, last - first + 1)
                .Select(seed => seed.ToString(CultureInfo.InvariantCulture))
                .Select(seed => new Variant(Seed + seed, With(all, [KeyValuePair.Create(Seed, seed)]))),
        ];
    }

    private static Variant Read(string text, IReadOnlyDictionary<string, string> all)
    {
        int colon = text.IndexOf(':', StringComparison.Ordinal);
        string name = colon < 0 ? "" : text[..colon];
        if (name.Length == 0 || name.Contains('=', StringComparison.Ordinal))
            throw new ArgumentsException($"{Option} is '{text}', {Expected}");
        if (!OutputFiles.CanBeNamed(name))
            throw new ArgumentsException($"{Option}: its files are named after it, and none can be called '{name}'");
        var own = new OrderedDictionary<string, string>();
        foreach (string one in Split(text[(colon + 1)..]))
        {
            int equals = one.IndexOf('=', StringComparison.Ordinal);
            if (equals < 0 || string.IsNullOrWhiteSpace(one[..equals]) || string.IsNullOrWhiteSpace(one[(equals + 1)..]))
                throw new ArgumentsException($"{Option} {name}: '{one}' is no value, {Expected}");
            if (!own.TryAdd(one[..equals], one[(equals + 1)..]))
                throw new ArgumentsException($"{Option} {name} gives '{one[..equals]}' twice");
        }

        return new Variant(name, With(all, own));
    }

    /// <summary>The values of all variants, and in their place or behind them those of one.</summary>
    private static OrderedDictionary<string, string> With(
        IReadOnlyDictionary<string, string> all,
        IEnumerable<KeyValuePair<string, string>> own
    )
    {
        var set = new OrderedDictionary<string, string>(all);
        foreach ((string name, string value) in own)
            set[name] = value;
        return set;
    }

    /// <summary>The values, parted by commas; one inside brackets belongs to the sum: <c>high==any(1,2)</c>.</summary>
    private static IEnumerable<string> Split(string text)
    {
        (int from, int brackets) = (0, 0);
        for (int i = 0; i < text.Length; i++)
        {
            brackets += text[i] switch
            {
                '(' => 1,
                ')' => -1,
                _ => 0,
            };
            if (text[i] != ',' || brackets > 0)
                continue;
            yield return text[from..i];
            from = i + 1;
        }

        yield return text[from..];
    }

    private static ArgumentsException TooMany(long count, int most) =>
        new(
            string.Create(
                CultureInfo.InvariantCulture,
                $"{count} variants are asked for, and one call makes {most} at the most: spread them over several"
            )
        );
}
