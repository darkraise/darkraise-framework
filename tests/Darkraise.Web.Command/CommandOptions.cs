using System.Globalization;
using Darkraise.Css;

namespace Darkraise.Web.Command;

internal enum OutputKind
{
    Boxes,
    Text,
    Markdown,
    Report,
    Value,
}

// The command line, read; Problem says what is wrong with it.
internal sealed record CommandOptions
{
    internal const string Usage =
        "usage: darkraise-webpage [--size WxH] [--scheme light|dark] [--wait MS] [--fonts DIR] [--shaped] [--max-chars N]\n"
        + "                         boxes|text|markdown|report|--eval SCRIPT  PAGE.html|--batch";

    private const int MaxSide = 32_767;

    // Ten minutes of the page's time.
    private const int MaxWait = 600_000;

    private const int MostChars = 100_000_000;

    internal OutputKind? Kind { get; private set; }

    internal string? Script { get; private set; }

    internal string? Page { get; private set; }

    internal bool IsBatch { get; private set; }

    internal string? Fonts { get; private set; }

    internal bool IsShaped { get; private set; }

    internal int Width { get; private set; } = 1280;

    internal int Height { get; private set; } = 800;

    internal CssColorScheme Scheme { get; private set; }

    internal TimeSpan Wait { get; private set; }

    internal int MaxChars { get; private set; } = 1_000_000;

    internal string? Problem { get; private set; }

    internal static CommandOptions Read(IReadOnlyList<string> args)
    {
        var options = new CommandOptions();
        for (int i = 0; i < args.Count && options.Problem is null; i++)
        {
            string name = args[i];
            if (name is "--size" or "--scheme" or "--wait" or "--fonts" or "--max-chars" or "--eval")
            {
                if (++i == args.Count)
                    options.Problem = $"{name} needs a value";
                else if (!options.Take(name, args[i]))
                    options.Problem ??= $"{name} does not take that value";
            }
            else if (name == "--batch")
                options.IsBatch = true;
            else if (name == "--shaped")
                options.IsShaped = true;
            else if (name.StartsWith('-'))
                options.Problem = $"unknown option {name}";
            else if (options.Kind is null && KindOf(name) is { } kind)
                options.Kind = kind;
            else if (options.Page is null)
                options.Page = name;
            else
                options.Problem = "more than one page; --batch reads them from the input";
        }
        if (options.Problem is null)
            options.Problem =
                options.Kind is null ? "no output is chosen"
                : options.IsBatch == options.Page is not null ? "give one page, or --batch"
                : null;
        return options;
    }

    private static OutputKind? KindOf(string name) =>
        name switch
        {
            "boxes" => OutputKind.Boxes,
            "text" => OutputKind.Text,
            "markdown" => OutputKind.Markdown,
            "report" => OutputKind.Report,
            _ => null,
        };

    private bool Take(string name, string value)
    {
        switch (name)
        {
            case "--size":
                int x = value.IndexOf('x', StringComparison.Ordinal);
                if (
                    x < 0
                    || Whole(value[..x], 1, MaxSide) is not { } width
                    || Whole(value[(x + 1)..], 1, MaxSide) is not { } height
                )
                    return false;
                (Width, Height) = (width, height);
                return true;
            case "--scheme":
                Scheme = value == "dark" ? CssColorScheme.Dark : CssColorScheme.Light;
                return value is "dark" or "light";
            case "--wait":
                if (Whole(value, 0, MaxWait) is not { } wait)
                    return false;
                Wait = TimeSpan.FromMilliseconds(wait);
                return true;
            case "--max-chars":
                if (Whole(value, 1, MostChars) is not { } most)
                    return false;
                MaxChars = most;
                return true;
            case "--eval":
                if (Kind is not null)
                {
                    Problem = "more than one output is chosen";
                    return false;
                }
                (Kind, Script) = (OutputKind.Value, value);
                return true;
            default:
                Fonts = value;
                return value.Length > 0;
        }
    }

    private static int? Whole(string text, int least, int most) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value) && value >= least && value <= most
            ? value
            : null;
}
