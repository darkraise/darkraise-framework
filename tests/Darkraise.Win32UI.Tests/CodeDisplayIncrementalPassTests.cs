using Darkraise.Git.Conflicts;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

// A pass reworked to follow the edit must give what a fresh CodeDisplay computes from the same text, and must visit only
// the edited and the painted lines.
[Collection("ThemeManager")]
public class CodeDisplayIncrementalPassTests
{
    private const int Backspace = 0x08;

    private static readonly Rectangle Viewport = new(0, 0, 1200, 700);

    public CodeDisplayIncrementalPassTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static string FixtureText(int lines, int conflicts) =>
        string.Join(
            '\n',
            MergeScaleFixture
                .Build(lines, conflicts)
                .Regions.SelectMany(region =>
                    region.Kind == ConflictRegionKind.Common ? region.Ours : [.. region.Ours, .. region.Theirs]
                )
        );

    private static CodeDisplay Editor(string code) =>
        new()
        {
            Code = code,
            Language = CodeLanguage.Json,
            Width = Viewport.Width,
            Height = Viewport.Height,
            ReadOnly = false,
        };

    private static RecordingDrawingContext Paint(CodeDisplay editor)
    {
        var context = new RecordingDrawingContext();
        editor.OnPaintContent(context, Viewport);
        return context;
    }

    private static int PaintedLines(RecordingDrawingContext context) =>
        context
            .Texts.Where(text => text.HAlign == 2 && int.TryParse(text.Text, out _))
            .Select(text => text.Text)
            .Distinct()
            .Count();

    private static List<(string, Darkraise.Win32UI.Graphics.Color, float, float)> Brackets(RecordingDrawingContext context) =>
        [
            .. context
                .Texts.Where(text => text.Text is "(" or ")" or "[" or "]" or "{" or "}")
                .Select(text => (text.Text, text.Color, text.X, text.Y)),
        ];

    private static long Visited(CodePassTimings timings, string pass) => timings.Passes.GetValueOrDefault(pass).LinesVisited;

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Bracket_depths_visit_only_edited_and_painted_lines(int seed)
    {
        var editor = Editor(FixtureText(30_000, 300));
        Paint(editor);
        var timings = new CodePassTimings();
        editor.PassTimingsForTest = timings;

        editor.TypeAtForTest(20, 0, 'x');
        int painted = PaintedLines(Paint(editor));

        Assert.InRange(painted, 21, 100);
        Assert.InRange(Visited(timings, "BracketDepths"), 1, 1 + painted);

        var random = new Random(seed);
        string[] inserts = ["{", "}", "[", "]", "\"", "\n", "{ \"a\": [", "] }"];
        bool commentOpen = false;
        int colored = 0;
        for (int i = 0; i < 200; i++)
        {
            int top = (i / 10 % 3) switch
            {
                0 => 0,
                1 => editor.MaxScrollYForTest / 2,
                _ => editor.MaxScrollYForTest,
            };
            editor.VerticalScrollOffset = top;
            int firstLine = editor.TopVisibleAnchorForTest.Line;
            int line = random.Next(2) == 0 ? random.Next(firstLine + 1) : firstLine + random.Next(painted - 1);
            line = Math.Min(line, editor.TextDocument.LineCount - 1);
            int column = random.Next(editor.TextDocument.GetLine(line).Length + 1);
            int edit = commentOpen ? 0 : random.Next(20);
            commentOpen = false;
            if (edit == 0)
                editor.Undo();
            else if (edit == 1)
            {
                // Takes the brackets of every line below it out of the count, until the undo that follows.
                editor.SetCaretForTest(line, 0);
                editor.TypeText("/*");
                commentOpen = true;
            }
            else if (edit < 5)
                editor.ReplaceLines(line, 1 + random.Next(3), []);
            else if (edit < 8)
            {
                editor.SetCaretForTest(line, column);
                editor.HandleKey(Backspace, false, false);
            }
            else
            {
                editor.SetCaretForTest(line, column);
                editor.TypeText(inserts[random.Next(inserts.Length)]);
            }

            editor.VerticalScrollOffset = top;
            var brackets = Brackets(Paint(editor));
            var fresh = Editor(editor.Code);
            fresh.VerticalScrollOffset = editor.VerticalScrollOffset;
            fresh.HorizontalScrollOffset = editor.HorizontalScrollOffset;
            Assert.Equal(Brackets(Paint(fresh)), brackets);
            colored += brackets.Select(bracket => bracket.Item2).Distinct().Count() > 1 ? 1 : 0;
        }
        Assert.True(colored > 100, $"only {colored} paints held brackets of more than one colour");
    }

    [Theory]
    [InlineData("resolved", false)]
    [InlineData("\"re(solved|quires)\"", true)]
    public void Search_matches_recompute_only_edited_lines(string query, bool regex)
    {
        var editor = Editor(FixtureText(3_000, 30));
        editor.Find(query, regex: regex);
        var timings = new CodePassTimings();
        editor.PassTimingsForTest = timings;

        editor.TypeAtForTest(20, 0, 'x');

        Assert.Equal(1, Visited(timings, "SearchMatches"));
        AssertMatchesAFreshSearch();

        var random = new Random(1);
        string[] texts = ["\"resolved\"", "\"requires\" \"resolved\"", "solved", "re", "\n", "\"resolved\"\n\"resolved\"", "x"];
        for (int i = 0; i < 100; i++)
        {
            int line = random.Next(editor.TextDocument.LineCount - 10);
            int column = random.Next(editor.TextDocument.GetLine(line).Length + 1);
            switch (random.Next(8))
            {
                case 0:
                    editor.Undo();
                    break;
                case 1:
                    editor.Redo();
                    break;
                case 2:
                    editor.ReplaceLines(line, random.Next(4), [.. Enumerable.Repeat("\"resolved\" ", random.Next(4))]);
                    break;
                case 3:
                    editor.ReplaceLinesBatch([
                        new(line, 2, ["\"resolved\""]),
                        new(line + 2, 0, ["\"requires\"", "", "\"resolved\""]),
                        new(line + 5, 3, []),
                    ]);
                    break;
                case 4:
                    editor.SetCaretForTest(line, column);
                    editor.AddCaretBelow();
                    editor.AddCaretBelow();
                    editor.TypeText(random.Next(2) == 0 ? "\n" : "\"resolved\"");
                    break;
                case 5:
                    editor.SetCaretForTest(line, 0);
                    editor.HandleKey(Backspace, false, false);
                    break;
                default:
                    editor.SetCaretForTest(line, column);
                    editor.TypeText(texts[random.Next(texts.Length)]);
                    break;
            }
            AssertMatchesAFreshSearch();
        }

        void AssertMatchesAFreshSearch()
        {
            var fresh = Editor(editor.Code);
            fresh.Find(query, regex: regex);
            Assert.NotEmpty(fresh.MatchesForTest);
            Assert.Equal(fresh.MatchesForTest, editor.MatchesForTest);
            Assert.InRange(editor.CurrentMatchIndex, 0, editor.MatchCount - 1);
        }
    }

    // The unit's matches are brought up to date from its changes in order, each in the coordinates of the one before it.
    [Fact]
    public void A_unit_of_overlapping_changes_searches_each_edited_line_once()
    {
        var editor = Editor(string.Join('\n', Enumerable.Range(0, 100).Select(i => $"foo {i}")));
        editor.Find("foo");
        var timings = new CodePassTimings();
        editor.PassTimingsForTest = timings;

        editor.ReplaceLinesBatch([new(10, 2, ["foo", "foo foo", "bar"]), new(12, 1, ["foo"]), new(40, 1, [])]);

        Assert.InRange(Visited(timings, "SearchMatches"), 4, 8);
        var fresh = Editor(editor.Code);
        fresh.Find("foo");
        Assert.Equal(fresh.MatchesForTest, editor.MatchesForTest);
    }
}
