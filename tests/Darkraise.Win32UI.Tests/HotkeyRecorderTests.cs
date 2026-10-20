namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;

public class HotkeyRecorderTests
{
    private const int Ctrl = 0x11;
    private const int Alt = 0x12;
    private const int KeyA = 0x41;
    private const int KeyK = 0x4B;
    private const int KeyS = 0x53;
    private const int F4 = 0x73;
    private static readonly TimeSpan T0 = TimeSpan.Zero;

    private static HotkeyRecorder Recording(HotkeyInputMode mode = HotkeyInputMode.Default)
    {
        var recorder = new HotkeyRecorder(mode, TimeSpan.FromSeconds(1.5));
        recorder.Start();
        return recorder;
    }

    [Fact]
    public void TheFirstNonModifierKeyCommitsTheChord()
    {
        var recorder = Recording();

        Assert.Equal(HotkeyRecordResult.Preview, recorder.KeyDown(Ctrl, true, false, false, T0));
        Assert.Equal((true, false, false), recorder.HeldModifiers);
        Assert.Equal(HotkeyRecordResult.Committed, recorder.KeyDown(KeyS, true, false, false, T0));

        Assert.Equal(new KeySequence(new KeyChord(KeyS, true, false, false)), recorder.Result);
        Assert.False(recorder.IsRecording);
    }

    [Fact]
    public void ARejectedKeyWhoseReleaseWasMissedCanBePressedAgain()
    {
        var recorder = Recording(HotkeyInputMode.ChordRequired);

        Assert.Equal(HotkeyRecordResult.Rejected, recorder.KeyDown(KeyA, false, false, false, T0));
        recorder.KeyDown(Ctrl, true, false, false, T0);

        Assert.Equal(HotkeyRecordResult.Committed, recorder.KeyDown(KeyA, true, false, false, T0));
        Assert.Equal(new KeySequence(new KeyChord(KeyA, true, false, false)), recorder.Result);
    }

    [Fact]
    public void ModifiersPressedAndReleasedAloneCancel()
    {
        var recorder = Recording();

        recorder.KeyDown(Ctrl, true, false, false, T0);

        Assert.Equal(HotkeyRecordResult.Cancelled, recorder.KeyUp(Ctrl, false, false, false));
        Assert.Null(recorder.Result);
        Assert.False(recorder.IsRecording);
    }

    [Fact]
    public void BareEscapeCancels()
    {
        var recorder = Recording();

        Assert.Equal(HotkeyRecordResult.Cancelled, recorder.KeyDown(VirtualKeys.Escape, false, false, false, T0));
        Assert.False(recorder.IsRecording);
    }

    [Fact]
    public void ChordRequiredRejectsABareKeyAndKeepsRecording()
    {
        var recorder = Recording(HotkeyInputMode.ChordRequired);

        Assert.Equal(HotkeyRecordResult.Rejected, recorder.KeyDown(KeyA, false, false, false, T0));
        Assert.NotNull(recorder.Error);
        Assert.True(recorder.IsRecording);
        recorder.KeyUp(KeyA, false, false, false);

        recorder.KeyDown(Ctrl, true, false, false, T0);
        Assert.Equal(HotkeyRecordResult.Committed, recorder.KeyDown(KeyA, true, false, false, T0));
        Assert.Null(recorder.Error);

        recorder.Start();
        Assert.Equal(HotkeyRecordResult.Rejected, recorder.KeyDown(KeyA, false, false, false, T0));
        Assert.Equal(HotkeyRecordResult.Cancelled, recorder.KeyDown(VirtualKeys.Escape, false, false, false, T0));
        Assert.Null(recorder.Error);
    }

    [Fact]
    public void SequenceTakesTwoChords()
    {
        var recorder = Recording(HotkeyInputMode.Sequence);

        recorder.KeyDown(Ctrl, true, false, false, T0);
        Assert.Equal(HotkeyRecordResult.Preview, recorder.KeyDown(KeyK, true, false, false, T0));
        recorder.KeyUp(KeyK, true, false, false);
        Assert.Equal(HotkeyRecordResult.Committed, recorder.KeyDown(KeyS, true, false, false, T0));

        Assert.Equal(
            new KeySequence(new KeyChord(KeyK, true, false, false), new KeyChord(KeyS, true, false, false)),
            recorder.Result
        );
    }

    [Fact]
    public void SequenceTimeoutCommitsTheFirstChordAlone()
    {
        var recorder = Recording(HotkeyInputMode.Sequence);

        recorder.KeyDown(Ctrl, true, false, false, T0);
        recorder.KeyDown(KeyK, true, false, false, T0);

        Assert.Equal(HotkeyRecordResult.None, recorder.Tick(TimeSpan.FromSeconds(1)));
        Assert.Equal(HotkeyRecordResult.Committed, recorder.Tick(TimeSpan.FromSeconds(1.5)));
        Assert.Equal(new KeySequence(new KeyChord(KeyK, true, false, false)), recorder.Result);
    }

    [Fact]
    public void ReleasingModifiersAfterTheFirstChordOfASequenceDoesNotCancel()
    {
        var recorder = Recording(HotkeyInputMode.Sequence);

        recorder.KeyDown(Ctrl, true, false, false, T0);
        recorder.KeyDown(KeyK, true, false, false, T0);
        recorder.KeyUp(KeyK, true, false, false);

        Assert.NotEqual(HotkeyRecordResult.Cancelled, recorder.KeyUp(Ctrl, false, false, false));
        Assert.True(recorder.IsRecording);
    }

    [Fact]
    public void ASecondStrokeAfterTheTimeoutCommitsTheFirstChordAlone()
    {
        var recorder = Recording(HotkeyInputMode.Sequence);
        recorder.KeyDown(Ctrl, true, false, false, T0);
        recorder.KeyDown(KeyK, true, false, false, T0);
        recorder.KeyUp(KeyK, true, false, false);

        // No Tick ran between the strokes, which is what a busy message loop does to the frame clock.
        Assert.Equal(HotkeyRecordResult.Committed, recorder.KeyDown(KeyS, true, false, false, TimeSpan.FromSeconds(2)));

        Assert.Equal(new KeySequence(new KeyChord(KeyK, true, false, false)), recorder.Result);
        Assert.False(recorder.IsRecording);
    }

    [Theory]
    [InlineData(1499, true)]
    [InlineData(1500, false)]
    public void ASecondStrokeJoinsTheSequenceOnlyBeforeTheTimeout(int atMs, bool joins)
    {
        var recorder = Recording(HotkeyInputMode.Sequence);
        recorder.KeyDown(Ctrl, true, false, false, T0);
        recorder.KeyDown(KeyK, true, false, false, T0);
        recorder.KeyUp(KeyK, true, false, false);

        Assert.Equal(
            HotkeyRecordResult.Committed,
            recorder.KeyDown(KeyS, true, false, false, TimeSpan.FromMilliseconds(atMs))
        );

        var first = new KeyChord(KeyK, true, false, false);
        var expected = joins ? new KeySequence(first, new KeyChord(KeyS, true, false, false)) : new KeySequence(first);
        Assert.Equal(expected, recorder.Result);
    }

    [Fact]
    public void EscapeAsTheSecondStrokeCancelsTheWholeSequence()
    {
        var recorder = Recording(HotkeyInputMode.Sequence);
        recorder.KeyDown(Ctrl, true, false, false, T0);
        recorder.KeyDown(KeyK, true, false, false, T0);
        recorder.KeyUp(KeyK, true, false, false);
        recorder.KeyUp(Ctrl, false, false, false);

        Assert.Equal(HotkeyRecordResult.Cancelled, recorder.KeyDown(VirtualKeys.Escape, false, false, false, T0));

        Assert.Null(recorder.Result);
        Assert.Null(recorder.PendingFirst);
        Assert.False(recorder.IsRecording);
    }

    [Fact]
    public void TheSameChordTwiceIsATwoStrokeSequence()
    {
        var recorder = Recording(HotkeyInputMode.Sequence);
        var ctrlK = new KeyChord(KeyK, true, false, false);
        recorder.KeyDown(Ctrl, true, false, false, T0);
        recorder.KeyDown(KeyK, true, false, false, T0);
        recorder.KeyUp(KeyK, true, false, false);

        Assert.Equal(HotkeyRecordResult.Committed, recorder.KeyDown(KeyK, true, false, false, T0));

        Assert.Equal(new KeySequence(ctrlK, ctrlK), recorder.Result);
    }

    [Fact]
    public void RepeatedKeyDownsAreIgnored()
    {
        var recorder = Recording();

        recorder.KeyDown(Ctrl, true, false, false, T0);

        Assert.Equal(HotkeyRecordResult.None, recorder.KeyDown(Ctrl, true, false, false, T0));
    }

    [Fact]
    public void TheStartingKeysRepeatAndReleaseAreIgnored()
    {
        var recorder = new HotkeyRecorder(HotkeyInputMode.Default, TimeSpan.FromSeconds(1.5));
        recorder.Start(VirtualKeys.Return);

        Assert.Equal(HotkeyRecordResult.None, recorder.KeyDown(VirtualKeys.Return, false, false, false, T0));
        Assert.Equal(HotkeyRecordResult.None, recorder.KeyUp(VirtualKeys.Return, false, false, false));
        Assert.True(recorder.IsRecording);
    }

    [Theory]
    [InlineData(0x5B)]
    [InlineData(0x5C)]
    [InlineData(0xE5)]
    public void WinKeysAndTheImeProcessKeyAreIgnored(int vk)
    {
        var recorder = Recording();

        Assert.Equal(HotkeyRecordResult.None, recorder.KeyDown(vk, false, false, false, T0));
        Assert.True(recorder.IsRecording);
    }

    [Fact]
    public void AltChordsAreRecorded()
    {
        var recorder = Recording();

        recorder.KeyDown(Alt, false, false, true, T0);
        recorder.KeyDown(F4, false, false, true, T0);

        Assert.Equal(new KeySequence(new KeyChord(F4, false, false, true)), recorder.Result);
    }

    [Fact]
    public void KeysAreIgnoredWhileNotRecording()
    {
        var recorder = new HotkeyRecorder(HotkeyInputMode.Default, TimeSpan.FromSeconds(1.5));

        Assert.Equal(HotkeyRecordResult.None, recorder.KeyDown(KeyS, true, false, false, T0));
        Assert.Null(recorder.Result);
    }
}
