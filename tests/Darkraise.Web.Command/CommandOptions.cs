using System.Globalization;
using Darkraise.Css;

namespace Darkraise.Web.Command;

internal enum OutputKind
{
    Boxes,
    Lines,
    Text,
    Markdown,
    Report,
    Picture,
    Value,
    Sections,
}

// The command line, read; Problem says what is wrong with it.
internal sealed record CommandOptions
{
    internal const string Usage =
        "usage: darkraise-webpage [--size WxH] [--scheme light|dark] [--wait MS] [--fonts DIR] [--shaped] [--max-chars N]\n"
        + "                         [--no-page-fonts|--linux-lines] [--replay DIR] [--picture-height N] [--also OUTPUT=FILE]...\n"
        + "                         boxes|lines|text|markdown|report|picture|--eval SCRIPT  PAGE.html|ADDRESS|--batch\n"
        + "       darkraise-webpage --to DIR sections BOOK";

    private const int MaxSide = 32_767;

    // Ten minutes of the page's time.
    private const int MaxWait = 600_000;

    private const int MostChars = 100_000_000;

    internal OutputKind? Kind { get; private set; }

    internal string? Script { get; private set; }

    internal string? Page { get; private set; }

    internal bool IsBatch { get; private set; }

    internal string? Fonts { get; private set; }

    // Whether a page's own fonts are read.
    internal bool LoadsFonts { get; private set; } = true;

    // Whether lines in a page's own font are as high as in Chrome on Linux.
    internal bool HasLinuxLines { get; private set; }

    // The folder of a recording, from which alone web addresses are answered.
    internal string? Replay { get; private set; }

    internal int PictureHeight { get; private set; } = 3000;

    // Further outputs of the same page, each with its file.
    internal List<(OutputKind Kind, string File)> Also { get; } = [];

    // Where the sections of a book are written to.
    internal string? Folder { get; private set; }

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
            if (
                name
                is "--size"
                    or "--scheme"
                    or "--wait"
                    or "--fonts"
                    or "--max-chars"
                    or "--eval"
                    or "--replay"
                    or "--picture-height"
                    or "--also"
                    or "--to"
            )
            {
                if (++i == args.Count)
                    options.Problem = $"{name} needs a value";
                else if (!options.Take(name, args[i]))
                    options.Problem ??= $"{name} does not take that value";
            }
            else if (name == "--batch")
                options.IsBatch = true;
            else if (name == "--no-page-fonts")
                options.LoadsFonts = false;
            else if (name == "--linux-lines")
                options.HasLinuxLines = true;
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
                : options.IsBatch && options.Also.Count > 0 ? "--also needs one page"
                : options.Kind == OutputKind.Sections != options.Folder is not null ? "sections and --to go together"
                : options.Kind == OutputKind.Sections && options.IsBatch ? "sections takes one book, and no --batch"
                : null;
        return options;
    }

    private static OutputKind? KindOf(string name) =>
        name switch
        {
            "boxes" => OutputKind.Boxes,
            "lines" => OutputKind.Lines,
            "text" => OutputKind.Text,
            "markdown" => OutputKind.Markdown,
            "report" => OutputKind.Report,
            "picture" => OutputKind.Picture,
            "sections" => OutputKind.Sections,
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
            case "--picture-height":
                if (Whole(value, 1, MaxSide) is not { } tall)
                    return false;
                PictureHeight = tall;
                return true;
            case "--also":
                int equals = value.IndexOf('=', StringComparison.Ordinal);
                if (
                    equals < 0
                    || equals == value.Length - 1
                    || KindOf(value[..equals]) is not { } also
                    || also == OutputKind.Sections
                )
                    return false;
                Also.Add((also, value[(equals + 1)..]));
                return true;
            case "--replay":
                Replay = value;
                return value.Length > 0;
            case "--eval":
                if (Kind is not null)
                {
                    Problem = "more than one output is chosen";
                    return false;
                }
                (Kind, Script) = (OutputKind.Value, value);
                return true;
            case "--to":
                Folder = value;
                return value.Length > 0;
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
