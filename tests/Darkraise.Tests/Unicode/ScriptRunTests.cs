using Darkraise.Text.Unicode;
using Xunit;

namespace Darkraise.Tests.Unicode;

/// <summary>
/// Script runs follow UAX #24's section 5: Common and Inherited characters join the run around them,
/// Script_Extensions narrow a run, combining marks never end one, and brackets take the script of the text around
/// them. Each expectation is worked out by hand from those rules.
/// </summary>
public sealed class ScriptRunTests
{
    private const UnicodeScript Latin = UnicodeScript.Latin;
    private const UnicodeScript Greek = UnicodeScript.Greek;

    [Fact]
    public void Common_characters_join_the_run_before_them()
    {
        // ", " joins the Latin run, "!" the Cyrillic one.
        Assert.Equal([new(0, 7, Latin), new(7, 4, UnicodeScript.Cyrillic)], Runs("Hello, \u043C\u0438\u0440!"));
    }

    [Fact]
    public void Common_characters_at_the_start_join_the_first_script()
    {
        Assert.Equal([new(0, 7, Latin)], Runs("123 abc"));
        Assert.Equal([new(0, 6, UnicodeScript.Common)], Runs("123 !?"));
    }

    [Fact]
    public void Inherited_characters_join_their_base()
    {
        // a + U+0301 is Latin, then Cyrillic; a mark at the start of the text joins what follows.
        Assert.Equal([new(0, 2, Latin), new(2, 1, UnicodeScript.Cyrillic)], Runs("a\u0301\u0431"));
        Assert.Equal([new(0, 2, Latin)], Runs("\u0301a"));
    }

    [Fact]
    public void A_mark_of_another_script_does_not_end_a_run()
    {
        // U+05B8 (Hebrew) after a Latin letter stays in the Latin run; after U+25CC (Common) it makes the run Hebrew.
        Assert.Equal([new(0, 3, Latin)], Runs("a\u05B8b"));
        Assert.Equal([new(0, 3, UnicodeScript.Hebrew)], Runs("\u25CC\u05B8\u05D0"));
    }

    [Fact]
    public void Script_extensions_narrow_the_run()
    {
        // U+0964 DEVANAGARI DANDA (Beng Deva Dogr ...) continues a Devanagari run, and starts a run after Latin text
        // that the next Devanagari letter settles.
        Assert.Equal([new(0, 3, UnicodeScript.Devanagari)], Runs("\u0928\u092E\u0964"));
        Assert.Equal([new(0, 3, Latin), new(3, 2, UnicodeScript.Devanagari)], Runs("abc\u0964\u0915"));
        // Left with all of its scripts, the danda's run takes the first in ISO 15924 code order: Beng.
        Assert.Equal([new(0, 3, Latin), new(3, 1, UnicodeScript.Bengali)], Runs("abc\u0964"));
        // U+0640 ARABIC TATWEEL (Adlm Arab ... Syrc) joins Arabic and Syriac alike.
        Assert.Equal([new(0, 3, UnicodeScript.Arabic)], Runs("\u0633\u0640\u0644"));
        Assert.Equal([new(0, 3, UnicodeScript.Syriac)], Runs("\u0710\u0640\u0712"));
    }

    [Fact]
    public void Brackets_take_the_script_of_the_text_around_them()
    {
        // "gamma (γ) is": the closing parenthesis pairs with the Latin opening one.
        Assert.Equal([new(0, 7, Latin), new(7, 1, Greek), new(8, 4, Latin)], Runs("gamma (\u03B3) is"));
        // An opening bracket at the start takes the script the run settles on.
        Assert.Equal([new(0, 4, Greek), new(4, 1, Latin)], Runs("(\u03B3) a"));
        // Nested: ")" pairs with the Latin "(", "]" with the Latin "[".
        Assert.Equal([new(0, 6, Latin), new(6, 1, Greek), new(7, 5, Latin), new(12, 1, Greek)], Runs("a [b (\u03B3) c] \u03B4"));
    }

    [Fact]
    public void Unpaired_brackets_are_common()
    {
        // ")" has no opener and "]" does not pair with "(": each joins the Greek run before it.
        Assert.Equal([new(0, 3, Greek), new(3, 1, Latin)], Runs("\u03B3) a"));
        Assert.Equal([new(0, 3, Latin), new(3, 3, Greek), new(6, 1, Latin)], Runs("a (\u03B3] b"));
    }

    [Fact]
    public void Angle_brackets_pair_by_canonical_equivalence()
    {
        // U+2329 pairs with U+3009, its closer U+232A's canonical equivalent.
        Assert.Equal([new(0, 3, Latin), new(3, 1, Greek), new(4, 3, Latin)], Runs("a \u2329\u03B3\u3009 b"));
    }

    [Fact]
    public void An_opening_bracket_past_the_stacks_depth_is_not_paired()
    {
        // 63 Latin "(" fill the stack; the Greek run's "(" is the 64th and is not pushed, so the final ")" pairs with
        // the 63rd, Latin one and joins the Latin "x". Were it pushed, the ")" would be Greek.
        string text = "a" + new string('(', 63) + "\u03B3(x)";
        Assert.Equal([new(0, 64, Latin), new(64, 2, Greek), new(66, 2, Latin)], Runs(text));
    }

    [Fact]
    public void Offsets_count_code_units_and_unassigned_characters_join()
    {
        // U+1E900 (Adlam) is two code units; U+0378 is unassigned and joins the Latin run.
        Assert.Equal([new(0, 1, Latin), new(1, 2, UnicodeScript.Adlam), new(3, 3, Latin)], Runs("a\U0001E900b\u0378c"));
    }

    [Fact]
    public void Empty_text_has_no_run() => Assert.Empty(Runs(""));

    [Fact]
    public void A_cancelled_token_stops_the_enumeration()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        Assert.Throws<OperationCanceledException>(() => ScriptRuns.Enumerate("abc", source.Token));

        using var later = new CancellationTokenSource();
        string text = string.Concat(Enumerable.Repeat("a\u03B3", 5_000));
        Assert.Throws<OperationCanceledException>(() =>
        {
            int count = 0;
            foreach (ScriptRun _ in ScriptRuns.Enumerate(text, later.Token))
            {
                if (++count == 1)
                    later.Cancel();
            }
            Assert.Fail($"{count} runs were enumerated after the cancellation");
        });
    }

    private static List<ScriptRun> Runs(string text)
    {
        var runs = new List<ScriptRun>();
        foreach (ScriptRun run in ScriptRuns.Enumerate(text))
            runs.Add(run);
        return runs;
    }
}
