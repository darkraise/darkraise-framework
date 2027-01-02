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

    internal static int Run(IReadOnlyList<string> args, TextReader input, TextWriter output, TextWriter errors)
    {
        CommandOptions options = CommandOptions.Read(args);
        if (options.Problem is not null)
        {
            errors.Write($"darkraise-webpage: {options.Problem}\n{CommandOptions.Usage}\n");
            return BadArguments;
        }
        if (options.Folder is { } folder)
            return SectionFiles.Write(options.Page!, folder, output, errors);
        if (MeasurerOf(options) is not { } measurer)
        {
            errors.Write("darkraise-webpage: no font that can be read; name a folder with --fonts\n");
            return BadArguments;
        }
        if (!options.IsBatch)
            return Show(options.Page!, options, measurer, output, errors);
        int worst = Done;
        while (input.ReadLine() is { } page)
        {
            if (page.Length == 0)
                continue;
            int code = Show(page, options, measurer, output, errors);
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

    private static int Show(string path, CommandOptions options, ITextMeasurer measurer, TextWriter writer, TextWriter errors)
    {
        var host = new CommandHost();
        using WebPage page = WebPage.Create(
            new WebPageOptions
            {
                TextMeasurer = measurer,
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
        Task<WebLoadResult> load = page.LoadAsync(path);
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
        var output = new BoundedText(writer, options.MaxChars);
        if (options.Kind == OutputKind.Value)
        {
            if (Value(page, options.Script!, output) is { } problem)
            {
                errors.Write($"darkraise-webpage: {path}: {problem}\n");
                return ScriptFailed;
            }
        }
        else if (options.Kind == OutputKind.Report)
            WriteReport(page.Report, output);
        else if (page is { Document: { } document, Layout: { } layout })
        {
            if (options.Kind is OutputKind.Boxes or OutputKind.Lines)
                BoxList.Write(document, layout, options.Kind == OutputKind.Lines, output);
            else
                new PageTextWriter(layout, options.Kind == OutputKind.Markdown, output).Write();
        }
        if (output.IsCut)
        {
            errors.Write($"darkraise-webpage: {path}: the output was cut; see --max-chars\n");
            return Cut;
        }
        if (page.HasStopped)
            errors.Write($"darkraise-webpage: {path}: the page stopped updating; see its report\n");
        return page.HasStopped || !isWhole ? Stopped : Done;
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

    private static void WriteReport(PageReport report, BoundedText output)
    {
        foreach (PageReportItem item in report.Items)
        {
            string severity = item.Severity == PageIssueSeverity.NotShown ? "not shown" : "ignored";
            string count = item.Count == 1 ? "" : FormattableString.Invariant($" ({item.Count} times)");
            output.WriteLine($"{severity}\t{item.Kind}\t{item.Location ?? "-"}\t{item.Message.ReplaceLineEndings(" ")}{count}");
        }
    }
}
