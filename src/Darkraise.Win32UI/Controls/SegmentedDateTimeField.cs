namespace Darkraise.Win32UI.Controls;

using System;
using System.Collections.Generic;
using System.Globalization;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>One date/time part a <see cref="SegmentedDateTimeField"/> can render — derived from
/// the culture-format letter classes (d/M/y/H,h/m/s/t), never from a literal pattern character.</summary>
internal enum DateTimePartKind
{
    Day,
    Month,
    Year,
    Hour,
    Minute,
    Second,
    AmPm,
}

/// <summary>
/// Masked date/time segment engine (docs/win32ui/design/date-time.md §DateInput; task 7.5a).
/// A single focusable, borderless <see cref="Control"/> — no native EDIT, no caret — that renders
/// culture-derived runs of digits (and literal separators) and edits them directly via
/// <see cref="OnChar"/>/<see cref="OnKeyDown"/>, mirroring <see cref="InputOTP"/>'s
/// no-EDIT/direct-router architecture. The active segment's focus expression is a
/// <c>SelectionFill</c> highlight, never a caret.
///
/// One engine, three consumers: <see cref="DateInput"/> hosts it directly today; TimePicker and
/// DatePicker (task 7.5b) will dock it inside a composite next to a trigger-icon strip, the same
/// way <see cref="NumberInput"/> docks a Flat <see cref="TextBox"/> next to its stepper. This
/// control never draws its own border/background (the host owns that chrome) — see
/// <see cref="DateInput.ComputeBoxStyle"/> for the wrapper side of that split.
/// </summary>
internal sealed class SegmentedDateTimeField : Control, IFrameTickable
{
    private sealed class Slot
    {
        public required DateTimePartKind Kind { get; init; }
        public required int DigitWidth { get; init; }
        public bool Is12Hour { get; init; }
        public int? Value { get; set; }
        public bool IsInvalid { get; set; }

        /// <summary>True once this segment holds a settled value — full digit width reached, an
        /// auto-advance-triggering digit, an arrow edit, an AM/PM key, or <see cref="SetDate"/>/
        /// <see cref="SetTime"/>. False for a mid-buffer partial digit (e.g. the "1" typed toward
        /// "11") and for an empty segment. Compose only ever looks at complete segments — a partial
        /// year digit like "2" is still a syntactically valid <see cref="DateOnly"/> year on its
        /// own, so without this flag a value would appear (and re-fire) after every keystroke.</summary>
        public bool IsComplete { get; set; }
    }

    private readonly struct RunMetrics
    {
        public required bool IsSegment { get; init; }
        public required int SegmentIndex { get; init; }
        public required float X { get; init; }
        public required float Width { get; init; }
        public required string Text { get; init; }
    }

    private readonly List<Slot> _segments = [];
    private readonly List<string> _separators = [];
    private int _activeIndex;
    private string _typedDigits = "";
    private int _highlightFadeFromIndex = -1;
    private float _highlightFadeElapsed;

    public SegmentedDateTimeField()
    {
        Focusable = true;
        Cursor = CursorType.IBeam;
        SetPattern("yyyy-MM-dd");
    }

    // ── Pattern ──

    public string Pattern { get; private set; } = "";

    /// <summary>Re-derive segments/separators from a .NET custom date/time format string. Wipes all
    /// segment values — a pattern change (culture swap) invalidates whatever was typed, same as the
    /// design doc's "Culture ... invalidates" rule.</summary>
    public void SetPattern(string pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        Pattern = pattern;
        ParsePattern(pattern);
        _activeIndex = 0;
        _typedDigits = "";
        _highlightFadeFromIndex = -1;
        RequestHostLayout();
        Invalidate();
    }

    private void ParsePattern(string pattern)
    {
        _segments.Clear();
        var separators = new List<string>();
        var literal = new System.Text.StringBuilder();
        DateTimePartKind? runKind = null;
        bool runIs12Hour = false;
        int runLength = 0;

        void EndRun()
        {
            if (runKind is not { } kind)
                return;
            _segments.Add(BuildSlot(kind, runLength, runIs12Hour));
            separators.Add(literal.ToString());
            literal.Clear();
            runKind = null;
            runLength = 0;
        }

        int i = 0;
        while (i < pattern.Length)
        {
            char c = pattern[i];
            if (c is '\'' or '"')
            {
                EndRun();
                char quote = c;
                i++;
                while (i < pattern.Length && pattern[i] != quote)
                    literal.Append(pattern[i++]);
                i++; // consume the closing quote (or run off the end of a malformed pattern)
                continue;
            }

            var kind = ClassifyChar(c, out bool is12);
            if (kind is { } k)
            {
                if (runKind == k && (k != DateTimePartKind.Hour || runIs12Hour == is12))
                {
                    runLength++;
                }
                else
                {
                    EndRun();
                    runKind = k;
                    runIs12Hour = is12;
                    runLength = 1;
                }
            }
            else
            {
                EndRun();
                literal.Append(c);
            }
            i++;
        }
        EndRun();
        separators.Add(literal.ToString()); // trailing literal after the last segment (usually "")

        if (_segments.Count == 0)
        {
            // No recognizable date/time letters at all — practically unreachable for a real culture
            // pattern, but keep the engine index-safe rather than dividing by a zero segment count.
            _segments.Add(BuildSlot(DateTimePartKind.Day, 2, false));
            separators.Clear();
            separators.Add(pattern);
            separators.Add("");
        }

        _separators.Clear();
        _separators.AddRange(separators);
    }

    private static DateTimePartKind? ClassifyChar(char c, out bool is12Hour)
    {
        is12Hour = false;
        switch (c)
        {
            case 'd' or 'D':
                return DateTimePartKind.Day;
            case 'M':
                return DateTimePartKind.Month;
            case 'y' or 'Y':
                return DateTimePartKind.Year;
            case 'H':
                return DateTimePartKind.Hour;
            case 'h':
                is12Hour = true;
                return DateTimePartKind.Hour;
            case 'm':
                return DateTimePartKind.Minute;
            case 's' or 'S':
                return DateTimePartKind.Second;
            case 't' or 'T':
                return DateTimePartKind.AmPm;
            default:
                return null;
        }
    }

    private static Slot BuildSlot(DateTimePartKind kind, int runLength, bool is12Hour)
    {
        int digitWidth = kind switch
        {
            DateTimePartKind.Year => runLength >= 4 ? 4 : 2,
            DateTimePartKind.AmPm => 2,
            _ => Math.Max(runLength, 2),
        };
        return new Slot
        {
            Kind = kind,
            DigitWidth = digitWidth,
            Is12Hour = is12Hour,
        };
    }

    private static (int Lo, int Hi) Range(Slot seg) =>
        seg.Kind switch
        {
            DateTimePartKind.Day => (1, 31),
            DateTimePartKind.Month => (1, 12),
            DateTimePartKind.Year => seg.DigitWidth == 2 ? (0, 99) : (0, 9999),
            DateTimePartKind.Hour => seg.Is12Hour ? (1, 12) : (0, 23),
            DateTimePartKind.Minute => (0, 59),
            DateTimePartKind.Second => (0, 59),
            DateTimePartKind.AmPm => (0, 1),
            _ => (0, 0),
        };

    private Slot? FindSlot(DateTimePartKind kind) => _segments.Find(s => s.Kind == kind);

    // ── Bounds (date) ──

    private DateOnly? _minDate;
    private DateOnly? _maxDate;

    public DateOnly? MinDate
    {
        get => _minDate;
        set
        {
            _minDate = value;
            RevalidateBounds();
        }
    }

    public DateOnly? MaxDate
    {
        get => _maxDate;
        set
        {
            _maxDate = value;
            RevalidateBounds();
        }
    }

    /// <summary>Re-run range validation after a bounds change so <see cref="HasError"/> and a
    /// consumer's composed value stay honest regardless of how the value arrived — tightening
    /// MaxDate below a held value flags it invalid, exactly as typing that value would. Notifies so
    /// a subscribed consumer (DateInput) recomputes and repaints.</summary>
    private void RevalidateBounds()
    {
        RevalidateDateComposition(clamp: false);
        SegmentsChanged?.Invoke();
        Invalidate();
    }

    // ── Value semantics ──

    /// <summary>True while typing a valid full date, calendar-invalid entry, or an out-of-[Min,Max]
    /// typed entry has left an offending segment flagged — never true from a partial (still-typing)
    /// value. The never-coerce rule: this is set, not silently corrected.</summary>
    public bool HasError => _segments.Exists(s => s.IsInvalid);

    /// <summary>Fires on every segment mutation — typing, arrows, Backspace/Delete, <see cref="SetDate"/>,
    /// <see cref="SetTime"/>, and <see cref="Clear"/>. Consumers recompute their own composed value and
    /// gate their own change event on that composed value actually changing (never on this raw signal).</summary>
    public event Action? SegmentsChanged;

    public event Action? FocusGained;
    public event Action? FocusLost;

    public bool TryComposeDate(out DateOnly value)
    {
        value = default;
        if (FindSlot(DateTimePartKind.Day) is not { IsComplete: true, IsInvalid: false, Value: { } d })
            return false;
        if (FindSlot(DateTimePartKind.Month) is not { IsComplete: true, IsInvalid: false, Value: { } m })
            return false;
        if (FindSlot(DateTimePartKind.Year) is not { IsComplete: true, IsInvalid: false, Value: { } y })
            return false;
        try
        {
            value = new DateOnly(y, m, d);
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    public void SetDate(DateOnly value)
    {
        var day = FindSlot(DateTimePartKind.Day);
        var month = FindSlot(DateTimePartKind.Month);
        var year = FindSlot(DateTimePartKind.Year);
        if (day is null || month is null || year is null)
            return;
        day.Value = value.Day;
        day.IsInvalid = false;
        day.IsComplete = true;
        month.Value = value.Month;
        month.IsInvalid = false;
        month.IsComplete = true;
        year.Value = value.Year;
        year.IsInvalid = false;
        year.IsComplete = true;
        _typedDigits = "";
        // Programmatic set honors the same range check as typing (I1): an out-of-[Min,Max] date is
        // flagged invalid, not silently accepted — so Value/HasError never depend on entry path.
        RevalidateDateComposition(clamp: false);
        SegmentsChanged?.Invoke();
        Invalidate();
    }

    /// <summary>Minimal time compose/decompose so the engine's surface is already exercised by a
    /// second consumer shape — TimePicker (7.5b) rebases on this without redesigning it. No
    /// Min/Max-time clamp yet; DateInput never calls this.</summary>
    public bool TryComposeTime(out TimeOnly value)
    {
        value = default;
        if (FindSlot(DateTimePartKind.Hour) is not { IsComplete: true, Value: { } h } hourSlot)
            return false;
        if (FindSlot(DateTimePartKind.Minute) is not { IsComplete: true, Value: { } m })
            return false;
        int hour24 = h;
        if (hourSlot.Is12Hour)
        {
            int pm = FindSlot(DateTimePartKind.AmPm)?.Value ?? 0;
            hour24 = h % 12 + (pm == 1 ? 12 : 0);
        }
        int second = FindSlot(DateTimePartKind.Second)?.Value ?? 0;
        try
        {
            value = new TimeOnly(hour24, m, second);
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    public void SetTime(TimeOnly value)
    {
        var hourSlot = FindSlot(DateTimePartKind.Hour);
        var minuteSlot = FindSlot(DateTimePartKind.Minute);
        if (hourSlot is null || minuteSlot is null)
            return;

        int h = value.Hour;
        if (hourSlot.Is12Hour)
        {
            if (FindSlot(DateTimePartKind.AmPm) is { } ampm)
            {
                ampm.Value = h >= 12 ? 1 : 0;
                ampm.IsInvalid = false;
                ampm.IsComplete = true;
            }
            h %= 12;
            if (h == 0)
                h = 12;
        }
        hourSlot.Value = h;
        hourSlot.IsInvalid = false;
        hourSlot.IsComplete = true;
        minuteSlot.Value = value.Minute;
        minuteSlot.IsInvalid = false;
        minuteSlot.IsComplete = true;
        if (FindSlot(DateTimePartKind.Second) is { } secondSlot)
        {
            secondSlot.Value = value.Second;
            secondSlot.IsInvalid = false;
            secondSlot.IsComplete = true;
        }
        _typedDigits = "";
        SegmentsChanged?.Invoke();
        Invalidate();
    }

    public void Clear()
    {
        foreach (var seg in _segments)
        {
            seg.Value = null;
            seg.IsInvalid = false;
            seg.IsComplete = false;
        }
        _typedDigits = "";
        SegmentsChanged?.Invoke();
        Invalidate();
    }

    private void RevalidateDateComposition(bool clamp)
    {
        var day = FindSlot(DateTimePartKind.Day);
        var month = FindSlot(DateTimePartKind.Month);
        var year = FindSlot(DateTimePartKind.Year);
        if (day is null || month is null || year is null)
            return;

        if (
            !day.IsComplete
            || !month.IsComplete
            || !year.IsComplete
            || day.Value is not { } dayValue
            || month.Value is not { } monthValue
            || year.Value is not { } yearValue
        )
        {
            day.IsInvalid = false;
            month.IsInvalid = false;
            year.IsInvalid = false;
            return;
        }

        DateOnly composed;
        try
        {
            composed = new DateOnly(yearValue, monthValue, dayValue);
        }
        catch (ArgumentOutOfRangeException)
        {
            // Calendar-invalid (e.g. Feb 30) — the day is the conventional offending part; never
            // silently coerce it to a valid day.
            day.IsInvalid = true;
            month.IsInvalid = false;
            year.IsInvalid = false;
            return;
        }

        if (MinDate is { } min && composed < min)
        {
            if (clamp)
                SetComposedDateInternal(min);
            else
                FlagAllDateSegmentsInvalid(day, month, year);
            return;
        }
        if (MaxDate is { } max && composed > max)
        {
            if (clamp)
                SetComposedDateInternal(max);
            else
                FlagAllDateSegmentsInvalid(day, month, year);
            return;
        }

        day.IsInvalid = false;
        month.IsInvalid = false;
        year.IsInvalid = false;
    }

    private static void FlagAllDateSegmentsInvalid(Slot day, Slot month, Slot year) =>
        (day.IsInvalid, month.IsInvalid, year.IsInvalid) = (true, true, true);

    private void SetComposedDateInternal(DateOnly d)
    {
        var day = FindSlot(DateTimePartKind.Day)!;
        var month = FindSlot(DateTimePartKind.Month)!;
        var year = FindSlot(DateTimePartKind.Year)!;
        day.Value = d.Day;
        month.Value = d.Month;
        year.Value = d.Year;
        day.IsInvalid = false;
        month.IsInvalid = false;
        year.IsInvalid = false;
        day.IsComplete = true;
        month.IsComplete = true;
        year.IsComplete = true;
    }

    // ── Active segment ──

    private int FirstEmptyOrFirstIndex()
    {
        for (int i = 0; i < _segments.Count; i++)
            if (!_segments[i].IsComplete)
                return i;
        return 0;
    }

    /// <summary>
    /// Commit a pending single digit in the active segment before focus leaves it (typed separator,
    /// arrow, Home/End, click-away, blur). A lone digit in a 2-digit box IS that box's value — the
    /// user deliberately moved on, so it settles complete (e.g. "1" typed in MM then Right → month 1).
    /// A partial multi-digit YEAR stays incomplete: a lone "2" in yyyy is not a year, so it must never
    /// compose. Fires <see cref="SegmentsChanged"/> when it actually settles a segment so a consumer's
    /// composed value (and <see cref="HasError"/>) picks up the newly-complete segment.
    /// </summary>
    private void FinalizePendingDigit()
    {
        if (_typedDigits.Length == 0)
            return;
        var seg = _segments[_activeIndex];
        _typedDigits = "";
        if (seg.DigitWidth != 2 || seg.IsComplete)
            return;
        seg.IsComplete = true;
        RevalidateDateComposition(clamp: false);
        SegmentsChanged?.Invoke();
        Invalidate();
    }

    private void SetActive(int index)
    {
        index = Math.Clamp(index, 0, _segments.Count - 1);
        FinalizePendingDigit(); // commit any pending single digit in the outgoing segment before moving
        if (index == _activeIndex)
            return;
        int previous = _activeIndex;
        _activeIndex = index;
        StartHighlightFade(previous);
        Invalidate();
    }

    private void MoveActive(int delta) => SetActive(_activeIndex + delta);

    private void AdvanceActive() => SetActive(_activeIndex + 1);

    // ── Keyboard / typing ──

    private void SetSegmentValue(int index, int? value, bool isComplete)
    {
        var seg = _segments[index];
        seg.Value = value;
        seg.IsInvalid = false;
        seg.IsComplete = isComplete;
        SegmentsChanged?.Invoke();
        Invalidate();
    }

    private static bool ForcesImmediateAdvance(Slot seg, int firstDigit)
    {
        if (seg.DigitWidth != 2)
            return false;
        var (_, hi) = Range(seg);
        return firstDigit * 10 > hi;
    }

    private bool IsSeparatorChar(char c) => _separators.Exists(s => s.Contains(c));

    protected internal override bool TakesTextInput => true;

    protected internal override void OnChar(char c)
    {
        if (!Enabled || _segments.Count == 0)
            return;
        var seg = _segments[_activeIndex];

        if (seg.Kind == DateTimePartKind.AmPm)
        {
            if (c is 'a' or 'A')
            {
                SetSegmentValue(_activeIndex, 0, isComplete: true);
                AdvanceActive();
            }
            else if (c is 'p' or 'P')
            {
                SetSegmentValue(_activeIndex, 1, isComplete: true);
                AdvanceActive();
            }
            return;
        }

        if (char.IsAsciiDigit(c))
        {
            int digit = c - '0';
            _typedDigits = _typedDigits.Length >= seg.DigitWidth ? c.ToString() : _typedDigits + c;
            bool complete = _typedDigits.Length >= seg.DigitWidth;
            bool forcedComplete = _typedDigits.Length == 1 && ForcesImmediateAdvance(seg, digit);
            SetSegmentValue(
                _activeIndex,
                int.Parse(_typedDigits, CultureInfo.InvariantCulture),
                isComplete: complete || forcedComplete
            );

            if (complete || forcedComplete)
            {
                _typedDigits = "";
                RevalidateDateComposition(clamp: false);
                AdvanceActive();
            }
            return;
        }

        if (_typedDigits.Length > 0 && IsSeparatorChar(c))
        {
            FinalizePendingDigit(); // a lone 2-digit value settles before the separator advances focus
            AdvanceActive();
        }
    }

    protected internal override bool OnKeyDown(int keyCode)
    {
        if (!Enabled || _segments.Count == 0)
            return false;

        switch (keyCode)
        {
            case VirtualKeys.Left:
                MoveActive(-1);
                return true;
            case VirtualKeys.Right:
                MoveActive(1);
                return true;
            case VirtualKeys.Home:
                SetActive(0);
                return true;
            case VirtualKeys.End:
                SetActive(_segments.Count - 1);
                return true;
            case VirtualKeys.Up:
                ApplyDelta(1);
                return true;
            case VirtualKeys.Down:
                ApplyDelta(-1);
                return true;
            case VirtualKeys.Back:
                _typedDigits = "";
                SetSegmentValue(_activeIndex, null, isComplete: false);
                RevalidateDateComposition(clamp: false);
                MoveActive(-1);
                return true;
            case VirtualKeys.Delete:
                _typedDigits = "";
                SetSegmentValue(_activeIndex, null, isComplete: false);
                RevalidateDateComposition(clamp: false);
                return true;
        }
        return false;
    }

    private void ApplyDelta(int delta)
    {
        var seg = _segments[_activeIndex];
        if (seg.Kind == DateTimePartKind.AmPm)
        {
            int cur = seg.Value ?? (delta > 0 ? 1 : 0);
            seg.Value = ((cur + delta) % 2 + 2) % 2;
        }
        else
        {
            var (lo, hi) = Range(seg);
            int range = hi - lo + 1;
            int cur = seg.Value ?? (delta > 0 ? lo - 1 : hi + 1);
            seg.Value = ((cur - lo + delta) % range + range) % range + lo;
        }
        seg.IsInvalid = false;
        seg.IsComplete = true;
        _typedDigits = "";
        RevalidateDateComposition(clamp: true);
        SegmentsChanged?.Invoke();
        Invalidate();
    }

    // ── Focus ──

    public void Focus() => (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.SetFocus(this, focusVisible: true);

    protected internal override void OnGotFocus()
    {
        base.OnGotFocus();
        if (IsFocusVisible)
            SetActive(FirstEmptyOrFirstIndex());
        FocusGained?.Invoke();
        Invalidate();
    }

    protected internal override void OnLostFocus()
    {
        base.OnLostFocus();
        FinalizePendingDigit(); // settle a lone digit the user typed then clicked/tabbed away from
        _highlightFadeFromIndex = -1;
        OwnerWindow?.FrameScheduler?.UnregisterContinuous(this);
        FocusLost?.Invoke();
        Invalidate();
    }

    protected override void OnDisposing()
    {
        OwnerWindow?.FrameScheduler?.UnregisterContinuous(this);
        base.OnDisposing();
    }

    // ── Mouse ──

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (!Enabled || button != MouseButton.Left || _segments.Count == 0)
            return;

        foreach (var run in BuildRuns(LocalContentBox().X))
        {
            if (run.IsSegment && x >= run.X && x < run.X + run.Width)
            {
                SetActive(run.SegmentIndex);
                return;
            }
        }
        SetActive(FirstEmptyOrFirstIndex());
    }

    // ── Highlight cross-fade (90ms micro, own clock — CL-17 dot-fade pattern) ──

    private void StartHighlightFade(int previousActive)
    {
        if (ThemeTokens.MotionMicroMs <= 0f)
        {
            _highlightFadeFromIndex = -1;
            return;
        }
        _highlightFadeFromIndex = previousActive;
        _highlightFadeElapsed = 0f;
        OwnerWindow?.FrameScheduler?.RegisterContinuous(this);
    }

    private float HighlightFadeEasedProgress
    {
        get
        {
            if (_highlightFadeFromIndex < 0)
                return 1f;
            float dur = ThemeTokens.MotionMicroMs;
            if (dur <= 0f)
                return 1f;
            return Easing.Entrance(Math.Clamp(_highlightFadeElapsed / dur, 0f, 1f));
        }
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        if (_highlightFadeFromIndex < 0)
        {
            OwnerWindow?.FrameScheduler?.UnregisterContinuous(this);
            return;
        }
        float dur = ThemeTokens.MotionMicroMs;
        _highlightFadeElapsed += deltaMs;
        if (dur <= 0f || _highlightFadeElapsed >= dur)
        {
            _highlightFadeFromIndex = -1;
            OwnerWindow?.FrameScheduler?.UnregisterContinuous(this);
        }
        Invalidate();
    }

    // ── Layout / paint (one measurement API throughout — ThemeRenderer.MeasureText/DrawText) ──

    private static string SegmentDisplayText(Slot seg)
    {
        if (seg.Value is { } v)
            return seg.Kind == DateTimePartKind.AmPm
                ? (v == 0 ? "AM" : "PM")
                : v.ToString("D" + seg.DigitWidth, CultureInfo.InvariantCulture);
        return PlaceholderText(seg);
    }

    private static string PlaceholderText(Slot seg)
    {
        // date-time.md:152 — TimePicker's AM/PM segment shows "--" empty, not its pattern
        // letters (every other kind shows its own letters, e.g. "dd"; AM/PM has no natural
        // letter-count mapping to a 2-glyph placeholder, so it gets a literal dash pair instead).
        if (seg.Kind == DateTimePartKind.AmPm)
            return "--";
        char letter = seg.Kind switch
        {
            DateTimePartKind.Day => 'd',
            DateTimePartKind.Month => 'm',
            DateTimePartKind.Year => 'y',
            DateTimePartKind.Hour => 'h',
            DateTimePartKind.Minute => 'm',
            DateTimePartKind.Second => 's',
            _ => '?',
        };
        return new string(letter, seg.DigitWidth);
    }

    private List<RunMetrics> BuildRuns(float startX)
    {
        var runs = new List<RunMetrics>(_segments.Count * 2 + 1);
        float cursor = startX + Tokens.SpacingMd;
        int segIndex = 0;

        for (int i = 0; i < _separators.Count; i++)
        {
            string lit = _separators[i];
            if (lit.Length > 0)
            {
                cursor += Tokens.SpacingXs;
                float w = ThemeRenderer.MeasureText(lit, Tokens.FontSizeMd, Tokens.FontWeightNormal).Width;
                runs.Add(
                    new RunMetrics
                    {
                        IsSegment = false,
                        SegmentIndex = -1,
                        X = cursor,
                        Width = w,
                        Text = lit,
                    }
                );
                cursor += w;
                cursor += Tokens.SpacingXs;
            }

            if (segIndex < _segments.Count)
            {
                var seg = _segments[segIndex];
                string text = SegmentDisplayText(seg);
                float tw = ThemeRenderer.MeasureText(text, Tokens.FontSizeMd, Tokens.FontWeightNormal).Width;
                float boxW = tw + Tokens.SpacingXs * 2;
                runs.Add(
                    new RunMetrics
                    {
                        IsSegment = true,
                        SegmentIndex = segIndex,
                        X = cursor,
                        Width = boxW,
                        Text = text,
                    }
                );
                cursor += boxW;
                segIndex++;
            }
        }
        return runs;
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        if (_segments.Count == 0)
            return;

        var runs = BuildRuns(contentArea.X);
        float lineH = ThemeRenderer.MeasureText("0", Tokens.FontSizeMd, Tokens.FontWeightNormal).Height;
        float pillH = lineH + Tokens.SpacingXs * 2;
        float pillTop = contentArea.Y + (contentArea.Height - pillH) / 2f;

        bool showHighlight = Enabled && IsFocused;
        float fade = HighlightFadeEasedProgress;

        foreach (var run in runs)
        {
            if (!run.IsSegment)
            {
                ThemeRenderer.DrawText(
                    ctx,
                    run.Text,
                    Tokens.ForegroundSubtle,
                    run.X,
                    contentArea.Y,
                    run.Width,
                    contentArea.Height,
                    Tokens.FontSizeMd,
                    Tokens.FontWeightNormal,
                    hAlign: 1,
                    vAlign: 1
                );
                continue;
            }

            int i = run.SegmentIndex;
            var seg = _segments[i];

            if (showHighlight)
            {
                float alpha =
                    i == _activeIndex ? fade
                    : i == _highlightFadeFromIndex ? 1f - fade
                    : 0f;
                if (alpha > 0f)
                {
                    var fill = Tokens.SelectionFill.WithAlpha((byte)(Tokens.SelectionFill.A * alpha));
                    float radius = MathF.Min(Tokens.RadiusSm, MathF.Min(run.Width, pillH) / 2f);
                    ctx.FillRoundedRect(run.X, pillTop, run.Width, pillH, radius, fill);
                }
            }

            var color =
                seg.IsInvalid ? Tokens.Destructive.Base
                : seg.Value is null ? Tokens.ForegroundSubtle
                : Tokens.Foreground;
            ThemeRenderer.DrawText(
                ctx,
                run.Text,
                color,
                run.X,
                contentArea.Y,
                run.Width,
                contentArea.Height,
                Tokens.FontSizeMd,
                Tokens.FontWeightNormal,
                hAlign: 1,
                vAlign: 1
            );
        }
    }

    public override Size MeasureOverride(Size available)
    {
        int w = 0;
        if (!HasExplicitWidth)
        {
            var runs = BuildRuns(0);
            float contentW = runs.Count > 0 ? runs[^1].X + runs[^1].Width : 0f;
            w = (int)MathF.Ceiling(contentW) + Tokens.SpacingMd;
        }
        var box = InflateByBoxInsets(new Size(w, Tokens.ControlHeight));
        return new Size(HasExplicitWidth ? AuthoredWidth : box.Width, HasExplicitHeight ? AuthoredHeight : box.Height);
    }

    // ── Test seams (HWND-free) ──

    internal int SegmentCountForTest => _segments.Count;

    internal DateTimePartKind SegmentKindForTest(int index) => _segments[index].Kind;

    internal int? SegmentValueForTest(int index) => _segments[index].Value;

    internal bool SegmentInvalidForTest(int index) => _segments[index].IsInvalid;

    internal bool SegmentCompleteForTest(int index) => _segments[index].IsComplete;

    internal int SegmentDigitWidthForTest(int index) => _segments[index].DigitWidth;

    internal string SeparatorForTest(int index) => _separators[index];

    internal int SeparatorCountForTest => _separators.Count;

    internal int ActiveIndexForTest => _activeIndex;

    internal void SetActiveIndexForTest(int index) => SetActive(index);

    internal int HighlightFadeFromIndexForTest => _highlightFadeFromIndex;

    internal float HighlightFadeProgressForTest => HighlightFadeEasedProgress;

    internal void TickForTest(float deltaMs) => ((IFrameTickable)this).OnFrameTick(deltaMs);

    internal string DisplayTextForTest(int index) => SegmentDisplayText(_segments[index]);

    internal (float X, float Width) SegmentRectForTest(int index)
    {
        foreach (var run in BuildRuns(LocalContentBox().X))
        {
            if (run.IsSegment && run.SegmentIndex == index)
                return (run.X, run.Width);
        }
        return (0f, 0f);
    }
}
