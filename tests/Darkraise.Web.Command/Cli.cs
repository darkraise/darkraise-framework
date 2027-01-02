using Darkraise.Css;
using Darkraise.Documents.Rendering;
using Darkraise.Layout;
using Darkraise.Layout.Text;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.FontCollections;

namespace Darkraise.Web.Command;

internal static class Cli
{
    internal const int Done = 0;
    internal const int NotOpened = 1;
    internal const int BadArguments = 2;
    internal const int ScriptFailed = 3;
    internal const int Stopped = 4;
    internal const int Cut = 5;

    private const int MaxMessage = 500;

    // What a page may write to its console in a report.
    private const int MaxConsoleLines = 500;
    private const int MaxConsoleLine = 2000;

    internal static int Run(IReadOnlyList<string> args, TextReader input, TextWriter output, TextWriter errors)
    {
        CommandOptions options = CommandOptions.Read(args);
        if (options.Problem is not null)
        {
            errors.Write($"darkraise-webpage: {options.Problem}\n{CommandOptions.Usage}\n");
            return BadArguments;
        }
        if (options.Folder is { } sections)
            return SectionFiles.Write(options.Page!, sections, output, errors);
        if (MeasurerOf(options) is not { } measurer)
        {
            errors.Write("darkraise-webpage: no font that can be read; name a folder with --fonts\n");
            return BadArguments;
        }
        RecordedNetwork? network = null;
        if (options.Replay is { } folder && (network = RecordedNetwork.Open(folder)) is null)
        {
            errors.Write($"darkraise-webpage: {folder} holds no recording that can be read\n");
            return BadArguments;
        }
        using RecordedNetwork? opened = network;
        if (!options.IsBatch)
            return Show(options.Page!, options, measurer, network, output, errors);
        int worst = Done;
        while (input.ReadLine() is { } page)
        {
            if (page.Length == 0)
                continue;
            int code = Show(page, options, measurer, network, output, errors);
            worst = Math.Max(worst, code);
            output.Write(FormattableString.Invariant($"\n== {code} {page}\n"));
            // The reader may wait for this page before it names the next.
            output.Flush();
            errors.Flush();
        }
        return worst;
    }

    // Null when there is no font that can be read.
    private static ITextMeasurer? MeasurerOf(CommandOptions options)
    {
        if (!options.IsShaped)
            return FontFolderTextMeasurer.Open(options.Fonts);
        FontCollection fonts = options.Fonts is { } folder
            ? new FontCollectionBuilder().AddFolder(folder).Build()
            : FontCollection.System;
        return fonts.Fonts.Count > 0 ? new ShapedTextMeasurer(fonts) : null;
    }

    private static int Show(
        string path,
        CommandOptions options,
        ITextMeasurer measurer,
        RecordedNetwork? network,
        TextWriter writer,
        TextWriter errors
    )
    {
        var host = new CommandHost(network?.Recorded ?? DateTimeOffset.UtcNow);
        var console = new List<string>();
        using WebPage page = WebPage.Create(
            new WebPageOptions
            {
                TextMeasurer = measurer,
                Network = network,
                LoadsFonts = options.LoadsFonts,
                PageFontLines = options.HasLinuxLines ? LinuxLines : null,
                // FreeType, which Chrome measures with on Linux, cuts a size to 1/64 px.
                PageFontSize = options.HasLinuxLines ? size => MathF.Floor(size * 64) / 64 : null,
                ScriptConsole = network is null ? null : (level, message) => Note(level.ToString(), message),
                WallClock = () => host.WallClock,
                RandomNumbers = network is null ? null : RecordedRandom.Numbers,
                LineBreaker = options.IsShaped ? UnicodeLineBreaker.Instance : SimpleLineBreaker.Instance,
                KeepsScriptEngine = options.Kind == OutputKind.Value,
                Media = new CssMedia
                {
                    ViewportWidth = options.Width,
                    ViewportHeight = options.Height,
                    ColorScheme = options.Scheme,
                },
            },
            host
        );
        Task<WebLoadResult> load = network is null ? page.LoadAsync(path) : page.LoadAsync(new WebNavigation { Address = path });
        host.RunQueue();
        if (!load.IsCompletedSuccessfully || !load.Result.IsLoaded)
        {
            string reason = load.IsCompletedSuccessfully ? load.Result.Reason ?? "" : "The page was replaced.";
            errors.Write($"darkraise-webpage: {path}: {reason}\n");
            return NotOpened;
        }
        host.Settle(page);
        bool isWhole = host.Wait(page, options.Wait);
        if (!isWhole)
            errors.Write($"darkraise-webpage: {path}: the wait was cut; the page's timers took too long\n");
        if (options.Kind == OutputKind.Value)
        {
            var value = new BoundedText(writer, options.MaxChars);
            if (Value(page, options.Script!, value) is { } problem)
            {
                errors.Write($"darkraise-webpage: {path}: {problem}\n");
                return ScriptFailed;
            }
            return End(value.IsCut);
        }
        bool isCut = Write(options.Kind!.Value, writer);
        foreach ((OutputKind kind, string file) in options.Also)
        {
            using var also = new StreamWriter(file);
            isCut |= Write(kind, also);
        }
        return End(isCut);

        void Note(string level, string message)
        {
            if (console.Count < MaxConsoleLines)
                console.Add(
                    $"console\t{level}\t-\t{Line(message.Length > MaxConsoleLine ? message[..MaxConsoleLine] : message)}"
                );
        }

        bool Write(OutputKind kind, TextWriter to)
        {
            var output = new BoundedText(to, options.MaxChars);
            if (kind == OutputKind.Report)
                WriteReport(page.Report, console, network, output);
            else if (kind == OutputKind.Picture)
                PictureWriter.Write(page, host, measurer, options.PictureHeight, to);
            else if (page is { Document: { } document, Layout: { } layout })
            {
                if (kind is OutputKind.Boxes or OutputKind.Lines)
                    BoxList.Write(document, layout, kind == OutputKind.Lines, output);
                else
                    new PageTextWriter(layout, kind == OutputKind.Markdown, output).Write();
            }
            return output.IsCut;
        }

        int End(bool wasCut)
        {
            if (wasCut)
            {
                errors.Write($"darkraise-webpage: {path}: the output was cut; see --max-chars\n");
                return Cut;
            }
            if (page.HasStopped)
                errors.Write($"darkraise-webpage: {path}: the page stopped updating; see its report\n");
            return page.HasStopped || !isWhole ? Stopped : Done;
        }
    }

    // Chrome on Linux alone moves a pixel from the ascent to a descent that rounds down, where text has subpixel positions.
    private static FontLineMetrics LinuxLines(FontLineMetrics metrics)
    {
        float ascent = MathF.Floor(metrics.Ascent + 0.5f);
        float descent = MathF.Floor(metrics.Descent + 0.5f);
        return descent < metrics.Descent && ascent >= 1 ? metrics with { Ascent = ascent - 1, Descent = descent + 1 } : metrics;
    }

    // Null when the script ran, and what stopped it otherwise.
    private static string? Value(WebPage page, string script, BoundedText output)
    {
        if (page.Dom is not { } dom)
            return "The page runs no scripts.";
        ScriptResult result = dom.Engine.Evaluate(script);
        dom.Checkpoint();
        if (result.Error is null && result.Value is { IsObject: true } value)
        {
            result = dom.Engine.RunTask(() => Realm.Stringify(dom.Realm, [value]));
            // A function has no JSON.
            if (result is { Error: null, Value.IsUndefined: true })
                result = new ScriptResult("[object Function]", null);
        }
        if (result.Error is { } error)
        {
            string text = error.Name.Length > 0 ? error.ToString() : "Uncaught " + error.Message;
            return text.Length <= MaxMessage ? text : string.Concat(text.AsSpan(0, MaxMessage), "…");
        }
        output.WriteLine(result.Value.ToString());
        return null;
    }

    private static string Line(string message) => message.ReplaceLineEndings(" ").Replace('\t', ' ');

    private static void WriteReport(PageReport report, List<string> console, RecordedNetwork? network, BoundedText output)
    {
        foreach (PageReportItem item in report.Items)
        {
            string severity = item.Severity == PageIssueSeverity.NotShown ? "not shown" : "ignored";
            string count = item.Count == 1 ? "" : FormattableString.Invariant($" ({item.Count} times)");
            output.WriteLine($"{severity}\t{item.Kind}\t{item.Location ?? "-"}\t{Line(item.Message)}{count}");
        }
        foreach (string line in console)
            output.WriteLine(line);
        foreach (string missing in network?.Missing ?? [])
            output.WriteLine($"not recorded\tNetwork\t-\t{missing}");
    }
}
