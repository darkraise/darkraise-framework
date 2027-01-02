using System.Globalization;
using Darkraise.Tests.Web.Page;
using Darkraise.Web.Command;

namespace Darkraise.Tests.Web.Command;

[Trait("Category", "Webview")]
public sealed class PageCommandTests
{
    private static readonly string Fonts = RepositoryFiles.Path("tests/assets/verification/webview");

    private static (int Code, string Output, string Errors) Run(string input, params string[] args)
    {
        var output = new StringWriter { NewLine = "\n" };
        var errors = new StringWriter { NewLine = "\n" };
        int code = Cli.Run(["--fonts", Fonts, .. args], new StringReader(input), output, errors);
        return (code, output.ToString(), errors.ToString());
    }

    private static string Show(string kind, string body, params string[] options)
    {
        using var folder = new TempFolder();
        string page = folder.Write("page.html", "<!DOCTYPE html><meta charset=utf-8><body>" + body);
        (int code, string output, string errors) = Run("", [.. options, kind, page]);
        Assert.Equal("", errors);
        Assert.Equal(Cli.Done, code);
        return output;
    }

    [Fact]
    public void Boxes_are_listed_by_path_with_a_dash_for_an_element_without_one()
    {
        string boxes = Show(
            "boxes",
            "<div style='width:50%;height:10.25px'><b style='display:none'></b></div><div style='height:5px;margin-left:-3px'></div>",
            "--size",
            "416x300"
        );

        Assert.Equal(
            """
            /html[1]	0 0 416 31.25
            /html[1]/body[1]	8 8 400 15.25
            /html[1]/body[1]/div[1]	8 8 200 10.25
            /html[1]/body[1]/div[1]/b[1]	-
            /html[1]/body[1]/div[2]	5 18.25 403 5

            """.ReplaceLineEndings("\n"),
            boxes
        );
    }

    // The box font's letters are as wide as they are high; the word of three has its own rectangle on each line it is on.
    [Fact]
    public void Lines_count_an_elements_own_text_and_name_the_parts_of_an_inline_one()
    {
        string lines = Show("lines", "<p style='margin:0;width:0'>a <a>b c</a></p>", "--size", "100x100");

        string[] cells = lines.Split('\n').First(line => line.Contains("/p[1]\t", StringComparison.Ordinal)).Split('\t');
        string[] link = lines.Split('\n').First(line => line.Contains("/a[1]\t", StringComparison.Ordinal)).Split('\t');
        Assert.Equal(("1", ""), (cells[2], cells[3]));
        Assert.Equal(("2", 2), (link[2], link[3].Split(';').Length));
    }

    [Fact]
    public void The_sections_of_a_book_are_written_as_pages()
    {
        using var folder = new TempFolder();
        string book = folder.Write(
            "book.fb2",
            "<FictionBook xmlns='http://www.gribuser.ru/xml/fictionbook/2.0'><description><title-info><lang>ar</lang></title-info></description>"
                + "<body><section><p>One</p></section></body></FictionBook>"
        );

        (int code, string output, string errors) = Run("", "--to", Path.Combine(folder.Path, "out"), "sections", book);

        Assert.Equal((Cli.Done, ""), (code, errors));
        string[] files = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.NotEmpty(files);
        string page = File.ReadAllText(Path.Combine(folder.Path, "out", files[^1]));
        Assert.StartsWith("<!DOCTYPE html>", page);
        Assert.Contains("One", page, StringComparison.Ordinal);
    }

    [Fact]
    public void A_book_that_is_none_is_not_opened()
    {
        using var folder = new TempFolder();
        string book = folder.Write("book.epub", "no book");

        (int code, _, string errors) = Run("", "--to", Path.Combine(folder.Path, "out"), "sections", book);

        Assert.Equal(Cli.NotOpened, code);
        Assert.Contains("book.epub", errors, StringComparison.Ordinal);
    }

    // Lines and blank lines are those of Chrome's innerText.
    [Fact]
    public void Text_is_what_the_page_shows()
    {
        string text = Show(
            "text",
            """
            <h1>Plan <em>one</em> </h1><nav style="display:flex"><a href=a>First</a> <a href=b>Second</a></nav>
            <p>Some  <strong>bold </strong>text.<br>Next   line</p><p style="display:none">gone</p>
            <p style="visibility:hidden">unseen</p><p style="text-transform:uppercase">loud</p>
            <ul><li>one<ul><li>inner</li></ul></li><li><p>two</p><p>more</p></li></ul>
            <pre>a
              b
            </pre>
            <table><tr><th>Name<th>Cost<tr><td>x<td>1</table>
            <details><summary>More</summary><p>hidden</p></details>
            """.ReplaceLineEndings("\n")
        );

        Assert.Equal(
            """
            Plan one
            First
            Second

            Some bold text.
            Next line

            LOUD

            one
            inner

            two

            more

            a
              b
            Name	Cost
            x	1
            More

            """.ReplaceLineEndings("\n"),
            text
        );
    }

    [Fact]
    public void Markdown_keeps_the_page_structure()
    {
        string markdown = Show(
            "markdown",
            """
            <h2>Plan <em>one</em></h2>
            <p>Some <strong>bold </strong>text, <a href="x y.html">a <b>link</b></a> and <code>a`b</code>.<br>Next <del>line</del></p>
            <ul><li>one<ul><li>inner</li></ul></li><li><p>two</p><p>more</p></li></ul>
            <ol start=3><li>three</li><li>four</li></ol>
            <blockquote><p>quoted</p><p>twice</p></blockquote>
            <pre><code class="language-js">if (a) {
              b();
            }
            </code></pre><hr>
            <table><thead><tr><th>Name<th>Cost<tbody><tr><td>a|b<td><p>1</p><tr><td colspan=2>all</table>
            <p><img src="i.svg" alt="A [pic]"></p>
            """.ReplaceLineEndings("\n")
        );

        Assert.Equal(
            """
            ## Plan *one*

            Some **bold** text, [a **link**](x%20y.html) and ``a`b``.\
            Next ~~line~~

            - one
              - inner
            - two

              more

            3. three
            4. four

            > quoted
            >
            > twice

            ```js
            if (a) {
              b();
            }
            ```

            ---

            | Name | Cost |
            | --- | --- |
            | a\|b | 1 |
            | all | |

            ![A \[pic\]](i.svg)

            """.ReplaceLineEndings("\n"),
            markdown
        );
    }

    [Fact]
    public void Markdown_escapes_text_that_would_be_markup()
    {
        string markdown = Show(
            "markdown",
            "<p>1. not a list</p><p># no *heading* snake_case _x</p><p>- a &lt;b></p><div>2024 -1</div>"
        );

        Assert.Equal("1\\. not a list\n\n\\# no \\*heading\\* snake_case \\_x\n\n\\- a \\<b>\n\n2024 -1\n", markdown);
    }

    [Theory]
    [InlineData("&amp;copy; a &amp; b; &amp;#38;", "\\&copy; a & b; \\&#38;\n")]
    [InlineData("~~x~~ a~b", "\\~~x\\~~ a~b\n")]
    [InlineData("wow!<a href=u>link</a>", "wow\\![link](u)\n")]
    [InlineData("Title<br>===", "Title\\\n\\===\n")]
    public void Markdown_escapes_what_would_be_read_as_something_else(string body, string expected) =>
        Assert.Equal(expected, Show("markdown", body));

    // Each of the 2,000 parts of the outer link would end with its address, 100 KB long.
    [Fact]
    public void A_link_cut_into_parts_writes_its_address_no_further_than_the_limit()
    {
        using var folder = new TempFolder();
        string page = folder.Write(
            "page.html",
            """
            <h1></h1><script>
            const outer = document.createElement('a');
            outer.href = '#' + 'x'.repeat(100000);
            for (let i = 0; i < 2000; i++) {
              const inner = document.createElement('a');
              inner.href = '#';
              inner.textContent = 'y';
              outer.append('x', inner);
            }
            document.querySelector('h1').append(outer);
            </script>
            """
        );
        long before = GC.GetAllocatedBytesForCurrentThread();

        (int code, string output, _) = Run("", "--max-chars", "1000", "markdown", page);

        Assert.Equal((Cli.Cut, 1000), (code, output.Length));
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 100_000_000);
    }

    [Fact]
    public void A_thrown_value_that_is_no_error_is_shown_as_it_is()
    {
        using var folder = new TempFolder();
        string page = folder.Write("page.html", "x");

        (int code, _, string errors) = Run("", "--eval", "throw 1", page);

        Assert.Equal((Cli.ScriptFailed, $"darkraise-webpage: {page}: Uncaught 1\n"), (code, errors));
    }

    [Theory]
    [InlineData("1 + 1.5", "2.5\n")]
    [InlineData("document.querySelector('b').textContent", "bold\n")]
    [InlineData("({ a: [1, null, 'x'] })", "{\"a\":[1,null,\"x\"]}\n")]
    [InlineData("undefined", "undefined\n")]
    [InlineData("innerWidth + 'x' + innerHeight + matchMedia('(prefers-color-scheme: dark)').matches", "500x400true\n")]
    public void A_script_gives_its_value_on_a_page_without_scripts(string script, string expected)
    {
        using var folder = new TempFolder();
        string page = folder.Write("page.html", "<b>bold</b>");

        Assert.Equal((Cli.Done, expected, ""), Run("", "--size", "500x400", "--scheme", "dark", "--eval", script, page));
    }

    [Fact]
    public void A_script_that_fails_is_an_exit_code_of_its_own()
    {
        using var folder = new TempFolder();
        string page = folder.Write("page.html", "x");

        (int code, string output, string errors) = Run("", "--eval", "throw new Error('no')", page);

        Assert.Equal((Cli.ScriptFailed, ""), (code, output));
        Assert.Contains("Error: no", errors, StringComparison.Ordinal);
    }

    [Fact]
    public void A_wait_runs_the_timers_due_in_it()
    {
        const string Body =
            "<p>now</p><script>setTimeout(() => { document.querySelector('p').textContent = 'later'; }, 5000)</script>";

        Assert.Equal("now\n", Show("text", Body, "--wait", "4000"));
        Assert.Equal("later\n", Show("text", Body, "--wait", "5500"));
    }

    [Fact]
    public void The_report_has_a_line_for_each_issue()
    {
        Assert.Equal(
            "not shown\tNetwork\tpage.html:1:42\tBlocked image https://example.com/a.png (network access is off)\n",
            Show("report", "<img src='https://example.com/a.png'>")
        );
    }

    [Fact]
    public void Output_is_cut_at_its_limit()
    {
        using var folder = new TempFolder();
        string page = folder.Write("page.html", "<p>abcdefgh</p>");

        (int code, string output, _) = Run("", "--max-chars", "3", "text", page);

        Assert.Equal((Cli.Cut, "abc"), (code, output));
    }

    [Fact]
    public void Shaped_text_is_kerned_as_in_a_book()
    {
        using var folder = new TempFolder();
        string font = RepositoryFiles.Path("tests/Darkraise.Imaging.Testing/Fuzzing/svg-draw.ttf");
        File.Copy(font, Path.Combine(folder.Path, "font.ttf"));
        string page = folder.Write("page.html", "<!DOCTYPE html><body style='font-size:100px'><b>A</b><b>V</b><b>AV</b>");
        const string Widths = "Array.from(document.querySelectorAll('b')).map(b => b.getBoundingClientRect().width).join()";

        double[] plain = Measured(),
            shaped = Measured("--shaped");

        Assert.Equal(plain[0], shaped[0], 0.001);
        Assert.Equal(plain[1], shaped[1], 0.001);
        Assert.Equal(plain[0] + plain[1], plain[2], 0.05);
        Assert.InRange(shaped[2], 0, plain[2] - 1);

        double[] Measured(params string[] options)
        {
            (int code, string output, string errors) = Run("", ["--fonts", folder.Path, .. options, "--eval", Widths, page]);
            Assert.Equal((Cli.Done, ""), (code, errors));
            return [.. output.Split(',').Select(width => double.Parse(width, CultureInfo.InvariantCulture))];
        }
    }

    [Fact]
    public void A_batch_reads_pages_from_the_input_and_ends_each_with_its_code()
    {
        using var folder = new TempFolder();
        string first = folder.Write("a.html", "one");
        string second = folder.Write("b.html", "two");
        string missing = Path.Combine(folder.Path, "c.html");

        (int code, string output, _) = Run($"{first}\n{missing}\n{second}\n", "text", "--batch");

        Assert.Equal(Cli.NotOpened, code);
        Assert.Equal($"one\n\n== 0 {first}\n\n== 1 {missing}\ntwo\n\n== 0 {second}\n", output);
    }

    // Asks another origin with a header of its own, which needs that server's word first.
    private const string RecordedPage = """
        <!DOCTYPE html><p>static</p><script>
        const ask = (address) => fetch(address, { headers: { 'x-own': '1' } }).then((r) => r.text(), () => 'none');
        document.cookie = 'k=v';
        console.warn('one\ntwo');
        Promise.all([ask('/moved'), ask('https://other.test/api'), ask('/unknown')]).then((all) => {
          document.querySelector('p').textContent = [...all, document.cookie].join(', ');
        });
        </script>
        """;

    private static string Record(TempFolder folder)
    {
        folder.Write("bodies/page", RecordedPage);
        folder.Write("bodies/end", "moved here");
        folder.Write("bodies/api", "of another site");
        folder.Write(
            "index.json",
            """
            { "answers": [
              { "method": "GET", "url": "https://site.test/", "status": 200, "statusText": "OK",
                "headers": [["content-type", "text/html"]], "body": "page" },
              { "method": "GET", "url": "https://site.test/moved", "status": 302, "statusText": "",
                "headers": [["location", "/end"]], "body": null },
              { "method": "GET", "url": "https://site.test/end", "status": 200, "statusText": "", "headers": [], "body": "end" },
              { "method": "GET", "url": "https://other.test/api", "status": 200, "statusText": "",
                "headers": [["access-control-allow-origin", "https://site.test"]], "body": "api" }
            ] }
            """
        );
        return folder.Path;
    }

    // The numbers are those of Node for timeOf in tools/webview/sites.mjs.
    [Fact]
    public void A_recording_gives_its_time_of_day_and_the_same_random_numbers()
    {
        using var folder = new TempFolder();
        folder.Write(
            "bodies/page",
            """
            <p id=t></p>
            <script>
            const random = Math.random();
            setTimeout(() => { t.textContent = new Date().toISOString().slice(0, 18) + ' ' + random; }, 3000);
            </script>
            """
        );
        folder.Write(
            "index.json",
            """
            { "recorded": "2026-03-04T05:06:20.000Z", "answers": [
              { "method": "GET", "url": "https://site.test/", "status": 200, "statusText": "OK",
                "headers": [["content-type", "text/html"]], "body": "page" }
            ] }
            """
        );

        (int code, string text, _) = Run("", "--replay", folder.Path, "--wait", "5000", "text", "https://site.test/");

        Assert.Equal(Cli.Done, code);
        Assert.StartsWith("2026-03-04T05:06:2 0.6270739405881613", text);
    }

    [Fact]
    public void A_recording_answers_in_place_of_the_servers()
    {
        using var folder = new TempFolder();
        string recording = Record(folder);
        string report = Path.Combine(folder.Path, "report");

        (int code, string text, string errors) = Run(
            "",
            "--replay",
            recording,
            "--also",
            $"report={report}",
            "text",
            "https://site.test/"
        );

        Assert.Equal((Cli.Done, "moved here, of another site, none, k=v\n", ""), (code, text, errors));
        Assert.EndsWith(
            "console\tWarn\t-\tone two\nnot recorded\tNetwork\t-\tGET https://site.test/unknown\n",
            File.ReadAllText(report)
        );
        Assert.Equal(Cli.NotOpened, Run("", "--replay", recording, "text", "https://elsewhere.test/").Code);
        Assert.Equal(Cli.BadArguments, Run("", "--replay", Path.Combine(recording, "bodies"), "text", "https://site.test/").Code);
    }

    [Fact]
    public void A_picture_holds_what_the_page_draws_in_one_file()
    {
        string picture = Show(
            "picture",
            """
            <style>body{margin:0;font:16px sans-serif}p{margin:0}</style>
            <p style="width:100px;height:20px;background:#f00;border-radius:4px;opacity:.5">a &lt; b</p>
            <img src="data:image/svg+xml,<svg xmlns='http://www.w3.org/2000/svg' width='4' height='4'><rect width='4' height='4'/></svg>">
            """,
            "--picture-height",
            "900"
        );

        Assert.Contains("width:1280px;height:900px", picture, StringComparison.Ordinal);
        Assert.Contains(
            "<div style=\"opacity:0.5\">\n"
                + "<div style=\"left:0px;top:0px;width:100px;height:20px;border-radius:4px 4px 4px 4px/4px 4px 4px 4px;background:rgb(255 0 0/1)\">",
            picture,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "font:400 16px 'WebBox',sans-serif;fill:rgb(0 0 0/1)\">a &lt; b</text>",
            picture,
            StringComparison.Ordinal
        );
        Assert.Contains("url(data:image/png;base64,", picture, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("vertical-rl", "matrix(0,1,-1,0,", "x=")]
    [InlineData("vertical-rl;text-orientation:upright", "matrix(0,1,-1,0,", "rotate(-90)")]
    public void A_picture_turns_the_letters_that_a_background_shows_through(string mode, string turn, string place)
    {
        string picture = Show(
            "picture",
            $"<p style=\"writing-mode:{mode};text-decoration:underline;background:linear-gradient(red,blue);background-clip:text;color:transparent\">ab</p>"
        );

        int start = picture.IndexOf("<clipPath", StringComparison.Ordinal);
        string clip = picture[start..picture.IndexOf("</clipPath>", start, StringComparison.Ordinal)];
        string text = clip[clip.IndexOf("<text", StringComparison.Ordinal)..];
        Assert.StartsWith("<text transform=\"" + turn, text, StringComparison.Ordinal);
        Assert.Contains(place, text, StringComparison.Ordinal);
        Assert.Contains("<path transform=\"" + turn, clip, StringComparison.Ordinal);
        Assert.DoesNotContain("<g", clip, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("text")]
    [InlineData("page.html")]
    [InlineData("--also text a.html")]
    [InlineData("--also shape=b text a.html")]
    [InlineData("--also text=b text --batch")]
    [InlineData("--picture-height 0 picture a.html")]
    [InlineData("text a.html b.html")]
    [InlineData("text a.html --batch")]
    [InlineData("--size 10 text a.html")]
    [InlineData("--size 0x10 text a.html")]
    [InlineData("--wait -1 text a.html")]
    [InlineData("--scheme blue text a.html")]
    [InlineData("text --eval 1 a.html")]
    [InlineData("--other text a.html")]
    [InlineData("sections a.epub")]
    [InlineData("--to out text a.html")]
    [InlineData("--to out sections --batch")]
    public void Arguments_it_does_not_know_are_refused(string args)
    {
        (int code, string output, string errors) = Run("", args.Split(' '));

        Assert.Equal((Cli.BadArguments, ""), (code, output));
        Assert.Contains("usage:", errors, StringComparison.Ordinal);
    }
}
