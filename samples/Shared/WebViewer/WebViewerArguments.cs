namespace Darkraise.Samples.WebViewer;

using System.Globalization;

/// <summary>
/// The viewer's command line: one page path, whether its scripts run, and for a capture its size, colour scheme, font and
/// scenario (UX-16).
/// </summary>
internal sealed record WebViewerArguments(
    string Page,
    string? CapturePath,
    int Width,
    int Height,
    string? ColorScheme,
    string? FontOverride,
    string? ScenarioPath,
    bool RunsScripts
)
{
    public const string Usage =
        "usage: darkraise-webview [--no-scripts] [--capture FILE.png [--size WxH] [--color-scheme light|dark]"
        + " [--font-override FONT.ttf] [--scenario FILE.json]] PAGE.html";

    /// <summary>Parses the arguments; null, with the reason, when they are not one page path and known options.</summary>
    public static WebViewerArguments? Parse(IReadOnlyList<string> args, out string? error)
    {
        error = null;
        var pages = new List<string>();
        string? capture = null,
            scheme = null,
            font = null,
            scenario = null;
        int width = 1280,
            height = 800;
        bool runsScripts = true;
        for (int i = 0; i < args.Count; i++)
        {
            string arg = args[i];
            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                pages.Add(arg);
                continue;
            }
            if (arg == "--no-scripts")
            {
                runsScripts = false;
                continue;
            }
            if (i + 1 >= args.Count)
            {
                error = $"{arg} needs a value";
                return null;
            }
            string value = args[++i];
            switch (arg)
            {
                case "--capture":
                    capture = value;
                    break;
                case "--size":
                    string[] parts = value.Split('x');
                    if (
                        parts.Length != 2
                        || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out width)
                        || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out height)
                        || width is < 100 or > 8000
                        || height is < 100 or > 8000
                    )
                    {
                        error = $"--size takes WxH, each 100 to 8000: {value}";
                        return null;
                    }
                    break;
                case "--color-scheme" when value is "light" or "dark":
                    scheme = value;
                    break;
                case "--font-override":
                    font = value;
                    break;
                case "--scenario":
                    scenario = value;
                    break;
                default:
                    error = $"unknown option or value: {arg} {value}";
                    return null;
            }
        }
        if (pages.Count > 1)
        {
            error = "more than one page given";
            return null;
        }
        if (pages.Count == 0 || string.IsNullOrWhiteSpace(pages[0]))
        {
            error = "no page given";
            return null;
        }
        return new WebViewerArguments(Path.GetFullPath(pages[0]), capture, width, height, scheme, font, scenario, runsScripts);
    }
}
