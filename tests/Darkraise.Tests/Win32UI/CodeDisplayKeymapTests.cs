namespace Darkraise.Tests.Win32UI;

using System;
using System.Collections.Generic;
using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The keymap: validating a set of bindings before it is installed, and the two-stroke prefix the
/// installed table arms. The hazard the prefix creates is that it EATS the next keystroke — the
/// stroke that ends a sequence nobody completed has to be processed exactly once, at the keydown
/// level and again at the text-input level, or a forgotten Ctrl+K silently swallows a character.
/// Most of what is below is about that; the happy path is one fact near the end.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayKeymapTests
{
    private const int K = 0x4B,
        C = 0x43,
        Q = 0x51,
        Esc = 0x1B,
        Slash = 0xBF;

    private static readonly IReadOnlySet<CodeEditorCommand> None = new HashSet<CodeEditorCommand>();

    public CodeDisplayKeymapTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private sealed class Clock
    {
        public long Now;

        public long Read() => Now;
    }

    private static (CodeDisplay Editor, Clock Clock) Editor()
    {
        var clock = new Clock();
        var cd = new CodeDisplay
        {
            Code = "alpha beta\n    gamma delta\nepsilon\n",
            Language = CodeLanguage.CSharp,
            Width = 600,
            Height = 400,
            ReadOnly = false,
            UseBuiltInFindBar = false,
        };
        cd.ChordClock = clock.Read;
        cd.LayoutForTest();
        return (cd, clock);
    }

    private static KeySequence Single(string chord) => new(KeyChord.Parse(chord));

    private static KeySequence Two(string first, string second) => new(KeyChord.Parse(first), KeyChord.Parse(second));

    private static CodeEditorBinding Bind(CodeEditorCommand command, KeySequence sequence) => new(command, sequence);

    /// <summary>
    /// EVERY prefix test owns its own sequence rather than reading one from a shipped preset: the
    /// presets arrive in Task 21, and a fact that depends on one cannot be run until then. Ctrl+K,
    /// Ctrl+C is deliberate — its second stroke IS a single-stroke binding (Copy), which is what
    /// separates a completed sequence from a fall-through.
    /// </summary>
    private static void ArmableSequence(CodeDisplay cd) =>
        cd.ApplyBindings(CodeEditorPreset.Current, [Bind(CodeEditorCommand.JoinLines, Two("Ctrl+K", "Ctrl+C"))], None);

    // ── Validation ──

    [Fact]
    public void TheSameSequenceOnTwoCommandsIsAConflict()
    {
        var conflicts = CodeEditorKeymap.Validate([Bind(CodeEditorCommand.Cut, Single("Ctrl+X")), Bind(CodeEditorCommand.Copy, Single("Ctrl+X"))]);

        var conflict = Assert.Single(conflicts);
        Assert.Equal(CodeEditorCommand.Cut, conflict.Existing);
        Assert.Equal(CodeEditorCommand.Copy, conflict.Incoming);
        Assert.Contains("Ctrl+X", conflict.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void TheSameBindingListedTwiceIsNotAConflict()
    {
        var conflicts = CodeEditorKeymap.Validate([Bind(CodeEditorCommand.Cut, Single("Ctrl+X")), Bind(CodeEditorCommand.Cut, Single("Ctrl+X"))]);

        Assert.Empty(conflicts);
    }

    [Fact]
    public void AliasesForOneCommandAreNotConflicts()
    {
        var conflicts = CodeEditorKeymap.Validate(
            [Bind(CodeEditorCommand.Redo, Single("Ctrl+Y")), Bind(CodeEditorCommand.Redo, Single("Ctrl+Shift+Z"))]
        );

        Assert.Empty(conflicts);
    }

    [Fact]
    public void ASingleStrokeThatIsAlsoAPrefixIsAConflict()
    {
        var conflicts = CodeEditorKeymap.Validate(
            [Bind(CodeEditorCommand.Cut, Single("Ctrl+K")), Bind(CodeEditorCommand.ToggleBookmark, Two("Ctrl+K", "Ctrl+K"))]
        );

        var conflict = Assert.Single(conflicts);
        Assert.Equal(CodeEditorCommand.Cut, conflict.Existing);
        Assert.Equal(CodeEditorCommand.ToggleBookmark, conflict.Incoming);
        Assert.Contains("Ctrl+K, Ctrl+K", conflict.Reason, StringComparison.Ordinal);
    }

    /// <summary>The same collision written the other way round. Order decides which side is called
    /// Existing, not which of the two happens to be the longer sequence.</summary>
    [Fact]
    public void APrefixShadowedByALaterSingleStrokeIsAlsoAConflict()
    {
        var conflicts = CodeEditorKeymap.Validate(
            [Bind(CodeEditorCommand.ToggleBookmark, Two("Ctrl+K", "Ctrl+K")), Bind(CodeEditorCommand.Cut, Single("Ctrl+K"))]
        );

        var conflict = Assert.Single(conflicts);
        Assert.Equal(CodeEditorCommand.ToggleBookmark, conflict.Existing);
        Assert.Equal(CodeEditorCommand.Cut, conflict.Incoming);
    }

    [Fact]
    public void TwoSequencesSharingOnlyTheirFirstStrokeAreNotConflicts()
    {
        var conflicts = CodeEditorKeymap.Validate(
            [
                Bind(CodeEditorCommand.CommentSelection, Two("Ctrl+K", "Ctrl+C")),
                Bind(CodeEditorCommand.UncommentSelection, Two("Ctrl+K", "Ctrl+U")),
                Bind(CodeEditorCommand.ClearBookmarks, Two("Ctrl+K", "Ctrl+L")),
            ]
        );

        Assert.Empty(conflicts);
    }

    /// <summary>
    /// A prefix that shadows an application shortcut is NOT found here. This list does not know
    /// which window it will be installed into; the settings adapter, which does, owns that scope.
    /// The fact exists so the silence is a decision rather than a gap.
    /// </summary>
    [Fact]
    public void APrefixThatShadowsAnAppLevelShortcutIsNotTheKeymapsConflictToFind()
    {
        var conflicts = CodeEditorKeymap.Validate([Bind(CodeEditorCommand.ToggleBookmark, Two("Ctrl+P", "Ctrl+B"))]);

        Assert.Empty(conflicts);
    }

    [Fact]
    public void AConflictingMapThrowsAndLeavesTheInstalledOneRunning()
    {
        var (cd, _) = Editor();
        cd.ApplyBindings(
            CodeEditorPreset.Current,
            [Bind(CodeEditorCommand.JoinLines, Single("Ctrl+Shift+C"))],
            new HashSet<CodeEditorCommand> { CodeEditorCommand.JoinLines }
        );

        Assert.Throws<ArgumentException>(
            () => cd.ApplyBindings(CodeEditorPreset.Current, [Bind(CodeEditorCommand.Cut, Single("Ctrl+X")), Bind(CodeEditorCommand.Copy, Single("Ctrl+X"))], None)
        );

        string before = cd.Code;
        Assert.True(cd.HandleKey(C, ctrl: true, shift: true));
        Assert.NotEqual(before, cd.Code); // the map that was already installed still dispatches
    }

    // ── The pending prefix ──

    [Fact]
    public void APrefixIsClaimedAndReported()
    {
        var (cd, _) = Editor();
        ArmableSequence(cd);

        string before = cd.Code;
        Assert.True(cd.HandleKey(K, ctrl: true, shift: false));
        Assert.Equal("Ctrl+K", cd.PendingPrefix);
        Assert.Equal(before, cd.Code);
    }

    [Fact]
    public void PendingPrefixChangedReportsTheTextAndThenNull()
    {
        var (cd, _) = Editor();
        ArmableSequence(cd);
        var seen = new List<string?>();
        cd.PendingPrefixChanged += seen.Add;

        cd.HandleKey(K, ctrl: true, shift: false);
        cd.HandleKey(C, ctrl: true, shift: false);

        Assert.Equal(["Ctrl+K", null], seen);
    }

    /// <summary>THE risk this whole mechanism carries. A prefix is pressed, abandoned, and the next
    /// single-stroke binding must still fire — the stroke that expires the prefix is the same stroke
    /// that has to run.</summary>
    [Fact]
    public void AnExpiredPrefixDoesNotSwallowTheNextSingleStroke()
    {
        var (cd, clock) = Editor();
        ArmableSequence(cd);

        Assert.True(cd.HandleKey(K, ctrl: true, shift: false));
        clock.Now += CodeDisplay.PendingPrefixTimeoutMs + 1;

        Assert.True(cd.HandleKey(Slash, ctrl: true, shift: false)); // Ctrl+/ — toggle line comment
        Assert.Null(cd.PendingPrefix);
        Assert.StartsWith("// alpha beta", cd.Code, StringComparison.Ordinal); // it RAN, it was not merely un-swallowed
    }

    [Fact]
    public void AStrokeInsideTheWindowThatCompletesNoSequenceStillRuns()
    {
        var (cd, clock) = Editor();
        ArmableSequence(cd);

        Assert.True(cd.HandleKey(K, ctrl: true, shift: false));
        clock.Now += 100; // well inside the window

        Assert.True(cd.HandleKey(Slash, ctrl: true, shift: false));
        Assert.Null(cd.PendingPrefix);
        Assert.StartsWith("// alpha beta", cd.Code, StringComparison.Ordinal);
    }

    /// <summary>The same claim one level lower: an unmatched second stroke that is ordinary typing
    /// has to reach the document, once. Asserting only at the keydown level would miss a prefix that
    /// clears correctly and then swallows the WM_CHAR.</summary>
    [Fact]
    public void AnUnmatchedSecondStrokeIsTypedExactlyOnce()
    {
        var (cd, clock) = Editor();
        ArmableSequence(cd);

        Assert.True(cd.HandleKey(K, ctrl: true, shift: false));
        clock.Now += 100;

        Assert.False(cd.HandleKey(Q, ctrl: false, shift: false)); // plain Q is not a command
        cd.OnChar('q');

        Assert.Null(cd.PendingPrefix);
        Assert.StartsWith("qalpha beta", cd.Code, StringComparison.Ordinal);
        Assert.Equal(1, cd.Code.Count(static ch => ch == 'q'));
    }

    [Fact]
    public void AnUnmatchedSecondStrokeAfterTheTimeoutIsAlsoTypedExactlyOnce()
    {
        var (cd, clock) = Editor();
        ArmableSequence(cd);

        Assert.True(cd.HandleKey(K, ctrl: true, shift: false));
        clock.Now += CodeDisplay.PendingPrefixTimeoutMs + 1;

        Assert.False(cd.HandleKey(Q, ctrl: false, shift: false));
        cd.OnChar('q');

        Assert.StartsWith("qalpha beta", cd.Code, StringComparison.Ordinal);
        Assert.Equal(1, cd.Code.Count(static ch => ch == 'q'));
    }

    /// <summary>Escape is the way out of a half-typed sequence: it cancels the prefix, types nothing,
    /// and is claimed — so it does not also reach an enclosing dialog and close it.</summary>
    [Fact]
    public void EscapeCancelsThePrefixAndTypesNothing()
    {
        var (cd, _) = Editor();
        ArmableSequence(cd);
        string before = cd.Code;

        Assert.True(cd.HandleKey(K, ctrl: true, shift: false));
        Assert.True(cd.HandleKey(Esc, ctrl: false, shift: false));

        Assert.Null(cd.PendingPrefix);
        Assert.Equal(before, cd.Code);
    }

    /// <summary>Paired negative: with no prefix armed, Escape with nothing to dismiss still bubbles,
    /// so the fact above is about the prefix and not about Escape becoming unconditionally
    /// claimed.</summary>
    [Fact]
    public void EscapeWithNoPrefixAndNothingToDismissStillBubbles()
    {
        var (cd, _) = Editor();
        ArmableSequence(cd);

        Assert.False(cd.HandleKey(Esc, ctrl: false, shift: false));
    }

    [Fact]
    public void APrefixPressedTwiceReplacesItselfAndRestartsTheClock()
    {
        var (cd, clock) = Editor();
        ArmableSequence(cd);

        Assert.True(cd.HandleKey(K, ctrl: true, shift: false));
        clock.Now += 1000;
        Assert.True(cd.HandleKey(K, ctrl: true, shift: false)); // Ctrl+K, Ctrl+K is unbound: it re-arms

        // Past the timeout measured from the FIRST press but not from the second. A prefix that did
        // not restart its clock has expired here; one that did has not.
        clock.Now += CodeDisplay.PendingPrefixTimeoutMs - 200;
        Assert.Equal("Ctrl+K", cd.PendingPrefix);

        // Paired positive, so the assertion above is about the restart and not about a prefix that
        // never expires at all.
        clock.Now += 400;
        Assert.True(cd.HandleKey(Slash, ctrl: true, shift: false));
        Assert.Null(cd.PendingPrefix);
        Assert.StartsWith("// alpha beta", cd.Code, StringComparison.Ordinal);
    }

    [Fact]
    public void FocusLossClearsThePendingPrefix()
    {
        var (cd, _) = Editor();
        ArmableSequence(cd);
        cd.HandleKey(K, ctrl: true, shift: false);
        Assert.Equal("Ctrl+K", cd.PendingPrefix);

        cd.OnLostFocus();

        Assert.Null(cd.PendingPrefix);
    }

    [Fact]
    public void ApplyingANewMapClearsThePendingPrefix()
    {
        var (cd, _) = Editor();
        ArmableSequence(cd);
        cd.HandleKey(K, ctrl: true, shift: false);
        Assert.Equal("Ctrl+K", cd.PendingPrefix);

        cd.ApplyBindings(CodeEditorPreset.Current, [], None);

        Assert.Null(cd.PendingPrefix);
    }

    [Fact]
    public void DisposalClearsThePendingPrefix()
    {
        var (cd, _) = Editor();
        ArmableSequence(cd);
        cd.HandleKey(K, ctrl: true, shift: false);
        Assert.Equal("Ctrl+K", cd.PendingPrefix);

        cd.Dispose();

        Assert.Null(cd.PendingPrefix);
    }

    /// <summary>The process going to the background drops the prefix, so it cannot be waiting when
    /// the user comes back to a window they left minutes ago.</summary>
    [Fact]
    public void ApplicationDeactivationClearsThePendingPrefix()
    {
        var (cd, _) = Editor();
        ArmableSequence(cd);
        cd.HandleKey(K, ctrl: true, shift: false);
        Assert.Equal("Ctrl+K", cd.PendingPrefix);

        try
        {
            PopupCaptureArbiter.Shared.NotifyAppActivationChanged(false);
            Assert.Null(cd.PendingPrefix);
        }
        finally
        {
            PopupCaptureArbiter.Shared.NotifyAppActivationChanged(true);
        }
    }

    [Fact]
    public void ACompletedSequenceRunsItsOwnCommandAndNotTheStrokeItEndsWith()
    {
        var (cd, clock) = Editor();
        int copies = 0;
        cd.ClipboardSet = _ =>
        {
            copies++;
            return true;
        };
        ArmableSequence(cd); // Ctrl+K, Ctrl+C — and Ctrl+C alone is Copy

        string before = cd.Code;
        Assert.True(cd.HandleKey(K, ctrl: true, shift: false));
        clock.Now += 200;
        Assert.True(cd.HandleKey(C, ctrl: true, shift: false));

        Assert.NotEqual(before, cd.Code); // JoinLines, the SEQUENCE's command, ran
        Assert.Equal(0, copies); // and the single-stroke Ctrl+C did not
        Assert.Null(cd.PendingPrefix);
    }

    // ── The legacy layer underneath ──

    /// <summary>Until something applies a keymap, nothing has changed: every chord this editor
    /// shipped with still reaches the command it always did.</summary>
    [Fact]
    public void WithNoKeymapAppliedTheShippedChordsStillWork()
    {
        var (cd, _) = Editor();

        Assert.True(cd.HandleKey(Slash, ctrl: true, shift: false));
        Assert.StartsWith("// alpha beta", cd.Code, StringComparison.Ordinal);
    }

    [Fact]
    public void AnOverriddenCommandLosesItsShippedChord()
    {
        var (cd, _) = Editor();
        int copies = 0;
        cd.ClipboardSet = _ =>
        {
            copies++;
            return true;
        };

        cd.ApplyBindings(
            CodeEditorPreset.Current,
            [Bind(CodeEditorCommand.Copy, Single("Ctrl+Shift+C"))],
            new HashSet<CodeEditorCommand> { CodeEditorCommand.Copy }
        );

        cd.HandleKey(C, ctrl: true, shift: false); // the old broad Ctrl+C
        Assert.Equal(0, copies);

        Assert.True(cd.HandleKey(C, ctrl: true, shift: true)); // the chord it was moved to
        Assert.Equal(1, copies);
    }

    /// <summary>The paired negative: a command nobody reassigned keeps the broad modifier test it
    /// shipped with, which is what lets an existing installation keep its shortcuts.</summary>
    [Fact]
    public void AnUnmodifiedCommandKeepsItsBroadModifierTest()
    {
        var (cd, _) = Editor();
        int copies = 0;
        cd.ClipboardSet = _ =>
        {
            copies++;
            return true;
        };

        cd.ApplyBindings(
            CodeEditorPreset.Current,
            [Bind(CodeEditorCommand.JoinLines, Single("Ctrl+Alt+J"))],
            new HashSet<CodeEditorCommand> { CodeEditorCommand.JoinLines }
        );

        Assert.True(cd.HandleKey(C, ctrl: true, shift: false));
        Assert.Equal(1, copies);
    }

    /// <summary>An explicit chord beats an inherited predicate, so a newly assigned Ctrl+Shift+C
    /// cannot be swallowed by the broad Ctrl+C the editor has always had.</summary>
    [Fact]
    public void AnExplicitChordDispatchesBeforeAnInheritedPredicate()
    {
        var (cd, _) = Editor();
        int copies = 0;
        cd.ClipboardSet = _ =>
        {
            copies++;
            return true;
        };

        cd.ApplyBindings(
            CodeEditorPreset.Current,
            [Bind(CodeEditorCommand.JoinLines, Single("Ctrl+Shift+C"))],
            new HashSet<CodeEditorCommand> { CodeEditorCommand.JoinLines }
        );

        string before = cd.Code;
        Assert.True(cd.HandleKey(C, ctrl: true, shift: true));

        Assert.NotEqual(before, cd.Code); // JoinLines ran
        Assert.Equal(0, copies); // Copy's broad Ctrl+C did not claim it first
    }

    /// <summary>Another preset is a different keymap, not this one with additions: a command it does
    /// not bind is unbound, and the shipped predicates do not leak into it.</summary>
    [Fact]
    public void AnotherPresetDoesNotInheritTheShippedPredicates()
    {
        var (cd, _) = Editor();
        int copies = 0;
        cd.ClipboardSet = _ =>
        {
            copies++;
            return true;
        };

        cd.ApplyBindings(CodeEditorPreset.VisualStudio2022, [Bind(CodeEditorCommand.Copy, Single("Ctrl+C"))], None);

        string before = cd.Code;
        Assert.False(cd.HandleKey(Slash, ctrl: true, shift: false)); // Ctrl+/ is unbound in this map
        Assert.Equal(before, cd.Code);

        Assert.True(cd.HandleKey(C, ctrl: true, shift: false));
        Assert.Equal(1, copies);
    }

    /// <summary>An exact chord is exact: the broad Ctrl+C the Current preset carries does not follow
    /// a command into a preset that binds it precisely.</summary>
    [Fact]
    public void AnExactChordDoesNotMatchAModifiedPress()
    {
        var (cd, _) = Editor();
        int copies = 0;
        cd.ClipboardSet = _ =>
        {
            copies++;
            return true;
        };

        cd.ApplyBindings(CodeEditorPreset.VisualStudio2022, [Bind(CodeEditorCommand.Copy, Single("Ctrl+C"))], None);

        Assert.False(cd.HandleKey(C, ctrl: true, shift: true));
        Assert.Equal(0, copies);
    }

    [Fact]
    public void ThePresetIsRememberedFromTheAppliedMap()
    {
        var (cd, _) = Editor();
        Assert.Equal(CodeEditorPreset.Current, cd.Preset);

        cd.ApplyBindings(CodeEditorPreset.VisualStudio2022, [], None);

        Assert.Equal(CodeEditorPreset.VisualStudio2022, cd.Preset);
    }
}
