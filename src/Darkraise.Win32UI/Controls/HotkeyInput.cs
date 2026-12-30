namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>Row height of a <see cref="HotkeyInput"/>.</summary>
public enum HotkeyInputSize
{
    /// <summary>The standard cell height.</summary>
    Md,

    /// <summary>The large cell height.</summary>
    Lg,
}

/// <summary>
/// A field that records the next key chord and shows it as keycaps. While it listens it receives every
/// key first, the window's own shortcuts included, so a shortcut is recorded instead of run.
/// </summary>
public sealed class HotkeyInput : Control, IFrameTickable
{
    private const int MinFieldWidth = 160;
    private const float SlotSize = 16f;
    private const float PulseMs = 1200f;
    private const float DotSize = 8f;

    private readonly HotkeyRecorder _recorder = new(HotkeyInputMode.Default, TimeSpan.FromSeconds(1.5));
    private KeySequence? _value;
    private Func<KeySequence, string?>? _conflictCheck;
    private HotkeyInputSize _size = HotkeyInputSize.Md;
    private string _placeholder = "Press a shortcut";
    private int _startingKey;
    private float _pulseMs;
    private bool _clearHovered;
    private (float X, float Y, float W, float H) _clearRect;

    /// <summary>Creates an empty, focusable hotkey input.</summary>
    public HotkeyInput()
    {
        Focusable = true;
        UsesBoxModel = true;
    }

    /// <summary>
    /// Raised after <see cref="Value"/> changed, from a recording that committed, a clear or an assignment.
    /// <see cref="IsRecording"/> is already false, and <see cref="ConflictOwner"/> and <see cref="ConflictMessage"/> are current.
    /// </summary>
    public event Action? ValueChanged;

    /// <summary>
    /// Raised after each recording that committed, with the shortcut it recorded, after <see cref="ValueChanged"/>.
    /// Unlike <see cref="ValueChanged"/> it is raised when the shortcut equals the previous <see cref="Value"/>, so a
    /// consumer that collects each pressed shortcut can show the last one and still hear it pressed again.
    /// </summary>
    public event Action<KeySequence>? Recorded;

    /// <summary>The recorded shortcut, or null when none is set. Setting it checks <see cref="ConflictCheck"/>.</summary>
    public KeySequence? Value
    {
        get => _value;
        set => SetValue(value);
    }

    /// <summary>
    /// What a recording accepts: any chord, a chord holding Ctrl or Alt, or a two-chord sequence. Changing it
    /// cancels a recording in progress.
    /// </summary>
    public HotkeyInputMode Mode
    {
        get => _recorder.Mode;
        set
        {
            if (_recorder.Mode == value)
                return;
            CancelRecording();
            _recorder.Mode = value;
            Invalidate();
        }
    }

    /// <summary>The row height.</summary>
    public HotkeyInputSize Size
    {
        get => _size;
        set
        {
            if (_size == value)
                return;
            _size = value;
            RequestHostLayout();
            Invalidate();
        }
    }

    /// <summary>The text shown while the input is empty and not recording.</summary>
    public string Placeholder
    {
        get => _placeholder;
        set
        {
            _placeholder = value ?? "";
            Invalidate();
        }
    }

    /// <summary>Returns the name of the command that already owns a sequence, or null when it is free.</summary>
    public Func<KeySequence, string?>? ConflictCheck
    {
        get => _conflictCheck;
        set
        {
            _conflictCheck = value;
            EvaluateConflict();
            Refresh();
        }
    }

    /// <summary>How long a Sequence input waits for the second chord before committing the first alone.</summary>
    public TimeSpan SecondStrokeTimeout
    {
        get => _recorder.SecondStrokeTimeout;
        set => _recorder.SecondStrokeTimeout = value;
    }

    /// <summary>Whether the input is listening for the next chord.</summary>
    public bool IsRecording => _recorder.IsRecording;

    /// <summary>The name <see cref="ConflictCheck"/> returned for the current <see cref="Value"/>; null without a conflict.</summary>
    public string? ConflictOwner { get; private set; }

    /// <summary>"Ctrl+S is already used by Save." for a hosting Field to show; null without a conflict.</summary>
    public string? ConflictMessage { get; private set; }

    internal Func<TimeSpan> Clock { get; set; } = () => TimeSpan.FromMilliseconds(Environment.TickCount64);

    /// <summary>Why the last key was refused while recording ("Add Ctrl or Alt to this shortcut."), for a hosting Field to show; null otherwise.</summary>
    public string? RejectionMessage => _recorder.Error;

    internal string? ErrorForTest => _recorder.Error;

    internal override bool YieldsPreviewChords => IsRecording;

    /// <inheritdoc />
    protected internal override bool WantsTabKey => IsRecording;

    /// <inheritdoc />
    protected internal override bool TakesTextInput => true;

    /// <summary>
    /// Starts listening for the next chord, moving keyboard focus to the input first when it sits in a
    /// window, because only the focused control receives the keys. Does nothing when the input is disabled
    /// or already recording.
    /// </summary>
    public void StartRecording()
    {
        if (!Enabled || IsRecording)
            return;
        if ((OwnerWindow ?? FindOwnerWindow())?.InputRouter is { } router && router.FocusedControl != this)
            router.SetFocus(this, focusVisible: true);
        _recorder.Start(_startingKey);
        _startingKey = 0;
        _pulseMs = 0f;
        if (OwnerWindow?.FrameScheduler is { } scheduler)
        {
            TickScheduler = scheduler;
            scheduler.RegisterContinuous(this);
        }
        Refresh();
    }

    /// <summary>Stops listening and keeps the current <see cref="Value"/>. Does nothing when not recording.</summary>
    public void CancelRecording()
    {
        if (!IsRecording)
            return;
        _recorder.Cancel();
        StopTicking();
    }

    private void StopTicking()
    {
        TickScheduler?.UnregisterContinuous(this);
        TickScheduler = null;
        Refresh();
    }

    private void Refresh()
    {
        InvalidateBoxStyle(animate: false);
        RequestHostLayout();
        Invalidate();
    }

    private void SetValue(KeySequence? value)
    {
        if (Nullable.Equals(_value, value))
            return;
        _value = value;
        EvaluateConflict();
        Refresh();
        ValueChanged?.Invoke();
    }

    private void EvaluateConflict()
    {
        ConflictOwner = _value is { } sequence ? _conflictCheck?.Invoke(sequence) : null;
        ConflictMessage = ConflictOwner is null ? null : $"{Describe(_value!.Value)} is already used by {ConflictOwner}.";
    }

    private static string Describe(KeySequence sequence) =>
        sequence.Second is { } second ? $"{sequence.First.Format()} {second.Format()}" : sequence.First.Format();

    /// <inheritdoc />
    protected internal override bool OnKeyDown(int keyCode)
    {
        if (!Enabled)
            return false;
        if (!IsRecording)
        {
            if (keyCode is VirtualKeys.Return or VirtualKeys.Space)
            {
                _startingKey = keyCode;
                StartRecording();
                return true;
            }
            if (keyCode is VirtualKeys.Delete or VirtualKeys.Back && _value is not null)
            {
                SetValue(null);
                return true;
            }
            return base.OnKeyDown(keyCode);
        }
        Apply(
            _recorder.KeyDown(
                keyCode,
                InputState.IsKeyDown(0x11),
                InputState.IsKeyDown(0x10),
                InputState.IsKeyDown(0x12),
                Clock()
            )
        );
        return true;
    }

    /// <inheritdoc />
    protected internal override void OnKeyUp(int keyCode)
    {
        if (IsRecording)
            Apply(_recorder.KeyUp(keyCode, InputState.IsKeyDown(0x11), InputState.IsKeyDown(0x10), InputState.IsKeyDown(0x12)));
        else
            base.OnKeyUp(keyCode);
    }

    /// <inheritdoc />
    protected internal override void OnChar(char c)
    {
        if (!IsRecording)
            base.OnChar(c);
    }

    private void Apply(HotkeyRecordResult result)
    {
        switch (result)
        {
            case HotkeyRecordResult.Committed:
                var committed = _recorder.Result;
                StopTicking();
                SetValue(committed);
                if (committed is { } sequence)
                    Recorded?.Invoke(sequence);
                break;
            case HotkeyRecordResult.Cancelled:
                StopTicking();
                break;
            case HotkeyRecordResult.Preview:
            case HotkeyRecordResult.Rejected:
                Refresh();
                break;
        }
    }

    /// <inheritdoc />
    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button != MouseButton.Left || !Enabled)
            return;
        if (!IsRecording && _value is not null && InClear(x, y))
        {
            SetValue(null);
            return;
        }
        StartRecording();
    }

    /// <inheritdoc />
    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        SetClearHovered(InClear(x, y));
    }

    /// <inheritdoc />
    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        SetClearHovered(false);
    }

    private void SetClearHovered(bool over)
    {
        if (over == _clearHovered)
            return;
        _clearHovered = over;
        Invalidate();
    }

    private bool InClear(int x, int y) =>
        x >= _clearRect.X && x < _clearRect.X + _clearRect.W && y >= _clearRect.Y && y < _clearRect.Y + _clearRect.H;

    /// <inheritdoc />
    protected internal override void OnLostFocus()
    {
        CancelRecording();
        base.OnLostFocus();
    }

    internal override void OnYieldInterrupted() => CancelRecording();

    /// <inheritdoc />
    protected override void OnDisabled() => CancelRecording();

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        _pulseMs = (_pulseMs + deltaMs) % PulseMs;
        TickRecorder();
        Invalidate();
    }

    internal void TickForTest() => TickRecorder();

    private void TickRecorder() => Apply(_recorder.Tick(Clock()));

    internal void PaintForTest(IDrawingContext ctx) => OnPaintContent(ctx, new Rectangle(0, 0, Width, Height));

    private enum RunKind
    {
        Cap,
        Plus,
        ChordGap,
        Ellipsis,
    }

    private List<(RunKind Kind, string Text)> BuildRun()
    {
        var chords = new List<IReadOnlyList<string>>();
        bool partial = false;
        if (IsRecording)
        {
            if (_recorder.PendingFirst is { } first)
            {
                chords.Add(CapsOf(first));
                partial = true;
            }
            var (ctrl, shift, alt) = _recorder.HeldModifiers;
            if (ctrl || shift || alt)
            {
                var held = new List<string>();
                if (ctrl)
                    held.Add("Ctrl");
                if (shift)
                    held.Add("Shift");
                if (alt)
                    held.Add("Alt");
                chords.Add(held);
                partial = true;
            }
        }
        else if (_value is { } value)
        {
            chords.Add(CapsOf(value.First));
            if (value.Second is { } second)
                chords.Add(CapsOf(second));
        }

        var run = new List<(RunKind Kind, string Text)>();
        for (int c = 0; c < chords.Count; c++)
        {
            if (c > 0)
                run.Add((RunKind.ChordGap, ""));
            for (int k = 0; k < chords[c].Count; k++)
            {
                if (k > 0)
                    run.Add((RunKind.Plus, "+"));
                run.Add((RunKind.Cap, chords[c][k]));
            }
        }
        if (partial)
            run.Add((RunKind.Ellipsis, "…"));
        return run;
    }

    private static List<string> CapsOf(KeyChord chord)
    {
        var parts = new List<string>();
        if (chord.Ctrl)
            parts.Add("Ctrl");
        if (chord.Shift)
            parts.Add("Shift");
        if (chord.Alt)
            parts.Add("Alt");
        parts.Add(new KeyChord(chord.KeyCode, false, false, false).Format());
        return parts;
    }

    private static float RunWidth(List<(RunKind Kind, string Text)> run)
    {
        float width = 0f;
        foreach (var (kind, text) in run)
        {
            width += kind switch
            {
                RunKind.Cap => KbdCapPainter.Measure(text, Kbd.KbdSize.Md).Width,
                RunKind.Plus => Tokens.SpacingXs * 2 + ThemeRenderer.MeasureText(text, Tokens.FontSizeSm).Width,
                RunKind.ChordGap => Tokens.SpacingSm,
                _ => Tokens.SpacingXs + ThemeRenderer.MeasureText(text, Tokens.FontSizeMd).Width,
            };
        }
        return width;
    }

    private const string ListeningText = "Listening…";

    private string EmptyText => IsRecording ? ListeningText : _placeholder;

    /// <inheritdoc />
    public override Layout.Size MeasureOverride(Layout.Size available)
    {
        int height = HasExplicitHeight ? AuthoredHeight : (Size == HotkeyInputSize.Lg ? Tokens.CellLg : Tokens.Cell);
        if (HasExplicitWidth)
            return new Layout.Size(AuthoredWidth, height);
        var run = BuildRun();
        // The wider of both empty texts, so the field keeps its width when recording starts.
        float runWidth =
            run.Count > 0
                ? RunWidth(run)
                : MathF.Max(
                    ThemeRenderer.MeasureText(_placeholder, Tokens.FontSizeMd).Width,
                    ThemeRenderer.MeasureText(ListeningText, Tokens.FontSizeMd).Width
                );
        float gap = run.Count > 0 ? Tokens.SpacingSm : 0f;
        int width = (int)MathF.Ceiling(Tokens.SpacingSm * 2 + runWidth + gap + SlotSize);
        return new Layout.Size(Math.Max(MinFieldWidth, width), height);
    }

    /// <inheritdoc />
    protected override BoxStyle ComputeBoxStyle()
    {
        bool invalid = ConflictOwner is not null || _recorder.Error is not null;
        return new BoxStyle
        {
            Background = Tokens.SurfaceSunken,
            BorderColor =
                invalid ? Tokens.Destructive.Base
                : IsRecording ? Tokens.BorderFocus
                : IsHovered ? Tokens.ControlBorderHover
                : Tokens.ControlBorder,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusMd),
            FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null,
        };
    }

    /// <inheritdoc />
    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        var run = BuildRun();
        bool invalid = ConflictOwner is not null || _recorder.Error is not null;
        Color? capText = invalid ? Tokens.Destructive.Base : null;
        float left = contentArea.X + Tokens.SpacingSm;
        float top = contentArea.Y;
        float height = contentArea.Height;

        if (run.Count == 0)
        {
            string text = EmptyText;
            var color = IsRecording ? Tokens.ForegroundMuted : Tokens.ForegroundSubtle;
            if (text.Length > 0)
                ThemeRenderer.DrawText(ctx, text, color, left, top, contentArea.Width, height, vAlign: 1);
        }

        float x = left;
        foreach (var (kind, text) in run)
        {
            switch (kind)
            {
                case RunKind.Cap:
                    var cap = KbdCapPainter.Measure(text, Kbd.KbdSize.Md);
                    KbdCapPainter.PaintCap(
                        ctx,
                        text,
                        Kbd.KbdSize.Md,
                        x,
                        top + (height - cap.Height) / 2f,
                        cap.Width,
                        cap.Height,
                        capText
                    );
                    x += cap.Width;
                    break;
                case RunKind.Plus:
                    float plusWidth = ThemeRenderer.MeasureText(text, Tokens.FontSizeSm).Width;
                    x += Tokens.SpacingXs;
                    ThemeRenderer.DrawText(
                        ctx,
                        text,
                        Tokens.ForegroundSubtle,
                        x,
                        top,
                        plusWidth,
                        height,
                        Tokens.FontSizeSm,
                        hAlign: 1,
                        vAlign: 1
                    );
                    x += plusWidth + Tokens.SpacingXs;
                    break;
                case RunKind.ChordGap:
                    x += Tokens.SpacingSm;
                    break;
                default:
                    float ellipsisWidth = ThemeRenderer.MeasureText(text, Tokens.FontSizeMd).Width;
                    x += Tokens.SpacingXs;
                    ThemeRenderer.DrawText(ctx, text, Tokens.ForegroundSubtle, x, top, ellipsisWidth, height, vAlign: 1);
                    x += ellipsisWidth;
                    break;
            }
        }

        PaintSlot(ctx, contentArea);
    }

    private void PaintSlot(IDrawingContext ctx, Rectangle contentArea)
    {
        float slotX = contentArea.X + contentArea.Width - Tokens.SpacingSm - SlotSize;
        float slotY = contentArea.Y + (contentArea.Height - SlotSize) / 2f;
        _clearRect = default;

        if (IsRecording)
        {
            float phase = ThemeTokens.MotionStateMs <= 0f ? 0f : 0.5f - 0.5f * MathF.Cos(2f * MathF.PI * _pulseMs / PulseMs);
            byte alpha = (byte)MathF.Round(255f * (1f - 0.6f * phase));
            ctx.FillEllipse(
                slotX + (SlotSize - DotSize) / 2f,
                slotY + (SlotSize - DotSize) / 2f,
                DotSize,
                DotSize,
                Tokens.Destructive.Base.WithAlpha(alpha)
            );
        }
        else if (_value is not null && (IsHovered || IsFocusVisible))
        {
            _clearRect = (slotX, slotY, SlotSize, SlotSize);
            if (_clearHovered)
                ctx.FillEllipse(slotX, slotY, SlotSize, SlotSize, Tokens.Surface3);
            IconPainter.Stroke(ctx, IconKind.X, slotX, slotY, SlotSize, Tokens.ForegroundMuted);
        }
        else
        {
            IconPainter.Stroke(ctx, IconKind.Keyboard, slotX, slotY, SlotSize, Tokens.ForegroundSubtle);
        }
    }
}
