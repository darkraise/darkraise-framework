namespace Darkraise.Win32UI.Controls;

using System.Globalization;
using Darkraise.Audio;
using Darkraise.Win32UI.Audio;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>What a <see cref="WaveformView"/> shows.</summary>
public enum WaveformViewState
{
    /// <summary>No audio: "No audio".</summary>
    Empty,

    /// <summary>The host is reading the file: "Reading…".</summary>
    Reading,

    /// <summary>A waveform.</summary>
    Loaded,

    /// <summary>The file could not be read: the reason.</summary>
    Failed,
}

/// <summary>
/// Shows an audio file's waveform: a lane per channel (one for a file of more than two), the part played in the
/// primary colour, a playhead, and a caption with the position, the length, the sample rate, the channels, the bit
/// rate and the codec. Given an <see cref="AudioPlayer"/> it follows the player's position and seeks it; without one
/// the host sets <see cref="Position"/>.
/// </summary>
/// <remarks>
/// A click or a drag moves the playhead and seeks on release. Keys while focused: Space plays or pauses the player, Left
/// and Right move <see cref="KeyStep"/>, Home and End go to the start and the end.
/// </remarks>
public class WaveformView : Control, IQuietFrameTickable
{
    /// <summary>The columns a host asks <see cref="WaveformPeaks.Compute"/> for: more than a pane is wide.</summary>
    public const int PeakColumns = 2048;

    /// <summary>How far Left and Right move.</summary>
    public static readonly TimeSpan KeyStep = TimeSpan.FromSeconds(5);

    private const int VkEnd = 0x23;
    private const int VkHome = 0x24;
    private const int VkLeft = 0x25;
    private const int VkRight = 0x27;

    private const int DefaultWidth = 480;
    private const int DefaultHeight = 160;

    private WaveformViewState _state;
    private string _failure = "";
    private AudioStreamInfo? _info;
    private WaveformPeaks? _peaks;
    private AudioPlayer? _player;
    private long _position;
    private long? _scrub;

    // A drag that selects: where it started, and whether it has moved far enough to be a drag rather than a click.
    private int _downX;
    private long _anchor;
    private bool _selecting;
    private long _selectionStart;
    private long _selectionEnd;
    private bool _registered;
    private bool _lastTickChanged;

    // What the last tick saw of the player, to tell a change.
    private (long Position, bool Playing, AudioPlayerState State, int Pixel) _seen;

    // The peaks resampled to the columns of the last paint.
    private int _columnsWidth = -1;
    private float[] _columnMinimum = [];
    private float[] _columnMaximum = [];

    public WaveformView()
    {
        UsesBoxModel = true;
        Focusable = true;
    }

    public override Size MeasureOverride(Size available) =>
        new(
            HasExplicitWidth ? AuthoredWidth : Math.Min(DefaultWidth, available.Width),
            HasExplicitHeight ? AuthoredHeight : Math.Min(DefaultHeight, available.Height)
        );

    /// <summary>Raised when the user moves the playhead: a release after a click or a drag, or a key.</summary>
    public event EventHandler? Seeked;

    /// <summary>Raised when the player starts or stops playing or changes state, as the view sees it on a frame.</summary>
    public event EventHandler? PlaybackChanged;

    /// <summary>What the view shows.</summary>
    public WaveformViewState State => _state;

    /// <summary>The file's format, once given.</summary>
    public AudioStreamInfo? Info => _info;

    /// <summary>The waveform, when <see cref="State"/> is <see cref="WaveformViewState.Loaded"/>.</summary>
    public WaveformPeaks? Peaks => _peaks;

    /// <summary>The failure shown, when <see cref="State"/> is <see cref="WaveformViewState.Failed"/>.</summary>
    public string Failure => _failure;

    /// <summary>Whether the caption is shown under the waveform.</summary>
    public bool ShowCaption
    {
        get;
        set
        {
            if (field == value)
                return;
            field = value;
            Invalidate();
        }
    } = true;

    /// <summary>
    /// The player the view follows and seeks; the view does not own it. Null leaves <see cref="Position"/> to the host.
    /// </summary>
    public AudioPlayer? Player
    {
        get => _player;
        set
        {
            if (_player == value)
                return;
            _player = value;
            _scrub = null;
            if (value is not null)
            {
                _position = value.Position;
                _seen = (value.Position, value.IsPlaying, value.State, PlayheadPixel(value.Position));
                RegisterTick();
            }
            Invalidate();
        }
    }

    /// <summary>The frame at the playhead: the player's when there is one.</summary>
    public long Position
    {
        get => _player?.Position ?? _position;
        set
        {
            long frame = Math.Max(0, value);
            if (FrameCount is long count)
                frame = Math.Min(frame, count);
            if (_player is not null)
                _player.Seek(frame);
            if (_position == frame && _player is null)
                return;
            _position = frame;
            Invalidate();
        }
    }

    /// <summary>
    /// Whether a drag selects a range of frames (<see cref="SelectionStart"/> to <see cref="SelectionEnd"/>) instead of
    /// scrubbing; a click still moves the playhead.
    /// </summary>
    public bool SelectsRange { get; set; }

    /// <summary>The first frame of the selected range; equal to <see cref="SelectionEnd"/> when nothing is selected.</summary>
    public long SelectionStart => _selectionStart;

    /// <summary>The frame after the last of the selected range.</summary>
    public long SelectionEnd => _selectionEnd;

    /// <summary>Whether a range is selected.</summary>
    public bool HasSelection => _selectionEnd > _selectionStart;

    /// <summary>Raised when the selected range changes, by a drag or by <see cref="Select"/>.</summary>
    public event EventHandler? SelectionChanged;

    /// <summary>Selects frames <paramref name="start"/> up to <paramref name="end"/> (in either order); equal ends clear it.</summary>
    /// <param name="start">One end.</param>
    /// <param name="end">The other end.</param>
    public void Select(long start, long end)
    {
        long count = FrameCount ?? long.MaxValue;
        (long from, long to) = start <= end ? (start, end) : (end, start);
        from = Math.Clamp(from, 0, count);
        to = Math.Clamp(to, from, count);
        if (from == _selectionStart && to == _selectionEnd)
            return;
        (_selectionStart, _selectionEnd) = (from, to);
        Invalidate();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The frames of the audio: the player's count, else the stream's, else the peaks'.</summary>
    public long? FrameCount => _player?.FrameCount ?? _info?.FrameCount ?? _peaks?.FrameCount;

    bool IQuietFrameTickable.LastTickChangedVisuals => _lastTickChanged;

    /// <summary>Shows "No audio".</summary>
    public void Clear() => Show(WaveformViewState.Empty, null, null, "");

    /// <summary>Shows "Reading…", with the caption of <paramref name="info"/> when it is known.</summary>
    public void SetReading(AudioStreamInfo? info = null) => Show(WaveformViewState.Reading, info, null, "");

    /// <summary>Shows a file's waveform.</summary>
    public void SetAudio(AudioStreamInfo info, WaveformPeaks peaks)
    {
        ArgumentNullException.ThrowIfNull(info);
        ArgumentNullException.ThrowIfNull(peaks);
        Show(WaveformViewState.Loaded, info, peaks, "");
    }

    /// <summary>Shows why a file could not be read.</summary>
    public void SetFailed(string reason)
    {
        ArgumentNullException.ThrowIfNull(reason);
        Show(WaveformViewState.Failed, null, null, reason);
    }

    private void Show(WaveformViewState state, AudioStreamInfo? info, WaveformPeaks? peaks, string failure)
    {
        (_state, _info, _peaks, _failure) = (state, info, peaks, failure);
        _position = 0;
        _scrub = null;
        _selecting = false;
        if (peaks is null || _selectionEnd > (FrameCount ?? 0))
            (_selectionStart, _selectionEnd) = (0, 0);
        _columnsWidth = -1;
        Invalidate();
    }

    // ── Text ──

    /// <summary>A time as the caption writes it: <c>m:ss.f</c>, or <c>h:mm:ss.f</c> from an hour.</summary>
    public static string FormatTime(TimeSpan time)
    {
        long tenths = (long)Math.Floor(Math.Max(0, time.TotalSeconds) * 10);
        long seconds = tenths / 10;
        string fraction = (tenths % 10).ToString(CultureInfo.InvariantCulture);
        return seconds >= 3600
            ? string.Create(CultureInfo.InvariantCulture, $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}.{fraction}")
            : string.Create(CultureInfo.InvariantCulture, $"{seconds / 60}:{seconds % 60:00}.{fraction}");
    }

    /// <summary>A format as the caption writes it, such as "44.1 kHz · Stereo · 128 kbps · Vorbis".</summary>
    public static string FormatInfo(AudioStreamInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        var parts = new List<string>
        {
            string.Create(CultureInfo.InvariantCulture, $"{info.SampleRate / 1000.0:0.###} kHz"),
            FormatChannels(info.Channels),
        };
        if (info.BitRate is int bits)
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"{Math.Round(bits / 1000.0):0} kbps"));
        parts.Add(info.Codec);
        return string.Join(" · ", parts);
    }

    /// <summary>A channel count in words: "Mono", "Stereo" or "6 channels".</summary>
    public static string FormatChannels(int channels) =>
        channels switch
        {
            1 => "Mono",
            2 => "Stereo",
            _ => string.Create(CultureInfo.InvariantCulture, $"{channels} channels"),
        };

    internal string PositionTextForTest => PositionText();

    private string PositionText()
    {
        if (_player?.State == AudioPlayerState.NoDevice)
            return "No audio output device";
        if (_player is { State: AudioPlayerState.Failed, Error: var error })
            return $"Playback failed: {error}";
        if (_info is null)
            return "";
        TimeSpan position = TimeSpan.FromSeconds((double)(_scrub ?? Position) / _info.SampleRate);
        string length = FrameCount is long count ? FormatTime(TimeSpan.FromSeconds((double)count / _info.SampleRate)) : "—";
        return $"{FormatTime(position)} / {length}";
    }

    // ── Input ──

    internal long FrameAtForTest(int x, Rectangle contentArea) => FrameAt(x, contentArea);

    private long FrameAt(int x, Rectangle contentArea)
    {
        if (FrameCount is not long count || contentArea.Width <= 0)
            return 0;
        double fraction = Math.Clamp((x - contentArea.X) / (double)contentArea.Width, 0, 1);
        return (long)Math.Round(fraction * count);
    }

    private bool CanSeek => _state == WaveformViewState.Loaded && FrameCount is > 0;

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button != MouseButton.Left || !CanSeek)
            return;
        _scrub = FrameAt(x, LocalContentBox());
        _downX = x;
        _anchor = _scrub.Value;
        _selecting = false;
        // A release outside the control must still end the drag.
        if (IsVisualNode)
            CaptureMouse();
        Invalidate();
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        if (_scrub is null)
            return;
        _scrub = FrameAt(x, LocalContentBox());
        if (SelectsRange && (_selecting || Math.Abs(x - _downX) > 3))
        {
            _selecting = true;
            Select(_anchor, _scrub.Value);
        }

        Invalidate();
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (_scrub is null)
            return;
        if (IsVisualNode)
            ReleaseMouseCapture();
        long frame = FrameAt(x, LocalContentBox());
        _scrub = null;
        if (_selecting)
        {
            // A drag selects and leaves the playhead at the start of the selection.
            _selecting = false;
            Select(_anchor, frame);
            SeekTo(_selectionStart);
            return;
        }

        SeekTo(frame);
    }

    protected internal override void OnMouseCaptureLost()
    {
        base.OnMouseCaptureLost();
        if (_scrub is null)
            return;
        _scrub = null;
        Invalidate();
    }

    protected internal override bool OnKeyDown(int keyCode)
    {
        if (!CanSeek)
            return base.OnKeyDown(keyCode);

        long step = (long)(KeyStep.TotalSeconds * _info!.SampleRate);
        switch (keyCode)
        {
            case VkSpace when _player is { State: AudioPlayerState.Paused or AudioPlayerState.Playing }:
                _player.IsPlaying = !_player.IsPlaying;
                PlaybackChanged?.Invoke(this, EventArgs.Empty);
                return true;
            case VkLeft:
                SeekTo(Position - step);
                return true;
            case VkRight:
                SeekTo(Position + step);
                return true;
            case VkHome:
                SeekTo(0);
                return true;
            case VkEnd:
                SeekTo(FrameCount ?? 0);
                return true;
            default:
                return base.OnKeyDown(keyCode);
        }
    }

    private void SeekTo(long frame)
    {
        Position = frame;
        Invalidate();
        Seeked?.Invoke(this, EventArgs.Empty);
    }

    // ── Ticks ──

    private void RegisterTick()
    {
        if (_registered || _player is null)
            return;
        if ((OwnerWindow ?? FindOwnerWindow())?.FrameScheduler is { } scheduler)
        {
            scheduler.RegisterContinuous(this);
            _registered = true;
        }
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        _lastTickChanged = false;
        if (_player is not { } player)
        {
            OwnerWindow?.FrameScheduler?.UnregisterContinuous(this);
            _registered = false;
            return;
        }

        var seen = (player.Position, player.IsPlaying, player.State, PlayheadPixel(player.Position));
        bool playback = seen.IsPlaying != _seen.Playing || seen.State != _seen.State;
        // A position that moves the playhead by less than a pixel, or the time text by less than a tenth, paints nothing new.
        bool moved = seen.Item4 != _seen.Pixel || Tenths(seen.Position) != Tenths(_seen.Position);
        _seen = seen;
        if (playback || moved)
        {
            _lastTickChanged = true;
            Invalidate();
        }
        if (playback)
            PlaybackChanged?.Invoke(this, EventArgs.Empty);
    }

    private long Tenths(long frame) => _info is null ? 0 : frame * 10 / _info.SampleRate;

    private int PlayheadPixel(long frame)
    {
        var area = WaveArea(LocalContentBox());
        return FrameCount is long count and > 0 ? (int)(area.Width * Math.Min(frame, count) / count) : 0;
    }

    // ── Paint ──

    protected override BoxStyle ComputeBoxStyle() =>
        new() { ClipContent = true, FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null };

    protected internal override void OnGotFocus()
    {
        base.OnGotFocus();
        InvalidateBoxStyle();
    }

    protected internal override void OnLostFocus()
    {
        base.OnLostFocus();
        InvalidateBoxStyle();
    }

    internal void PaintContentForTest(IDrawingContext ctx, Rectangle contentArea) => OnPaintContent(ctx, contentArea);

    private float CaptionHeight => ShowCaption ? Tokens.FontSizeSm + 2 * Tokens.SpacingXs : 0;

    private Rectangle WaveArea(Rectangle contentArea) =>
        new(contentArea.X, contentArea.Y, contentArea.Width, Math.Max(0, contentArea.Height - (int)Math.Ceiling(CaptionHeight)));

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        if (_player is not null)
            RegisterTick();

        var wave = WaveArea(contentArea);
        string? message = _state switch
        {
            WaveformViewState.Empty => "No audio",
            WaveformViewState.Reading => "Reading…",
            WaveformViewState.Failed => _failure,
            _ => null,
        };
        if (message is not null)
        {
            ThemeRenderer.DrawText(
                ctx,
                message,
                Tokens.ForegroundMuted,
                wave.X,
                wave.Y,
                wave.Width,
                wave.Height,
                Tokens.FontSizeMd,
                Tokens.FontWeightNormal,
                hAlign: 1,
                vAlign: 1,
                wordWrap: true
            );
        }
        else if (_peaks is { } peaks && wave.Width > 0 && wave.Height > 0)
        {
            PaintWave(ctx, wave, peaks);
        }

        if (ShowCaption && (_info is not null || _player?.State is AudioPlayerState.NoDevice or AudioPlayerState.Failed))
            PaintCaption(ctx, contentArea);
    }

    private void PaintWave(IDrawingContext ctx, Rectangle wave, WaveformPeaks peaks)
    {
        int columns = wave.Width;
        Resample(peaks, columns);
        long frame = _scrub ?? Position;
        int played = FrameCount is long count and > 0 ? (int)(columns * Math.Min(frame, count) / count) : 0;
        float gap = peaks.Lanes > 1 ? Tokens.SpacingXs : 0;
        float laneHeight = (wave.Height - gap * (peaks.Lanes - 1)) / peaks.Lanes;
        for (int lane = 0; lane < peaks.Lanes; lane++)
        {
            float top = wave.Y + lane * (laneHeight + gap);
            float centre = top + laneHeight / 2;
            float half = laneHeight / 2;
            for (int x = 0; x < columns; x++)
            {
                int at = lane * columns + x;
                float from = centre - Math.Clamp(_columnMaximum[at], -1, 1) * half;
                float to = centre - Math.Clamp(_columnMinimum[at], -1, 1) * half;
                // Silence is still a line a pixel high.
                float height = Math.Max(1, to - from);
                ctx.FillRectangle(
                    wave.X + x,
                    Math.Min(from, centre - 0.5f),
                    1,
                    height,
                    x < played ? Tokens.Primary.Base : Tokens.ForegroundMuted
                );
            }
        }

        if (HasSelection && FrameCount is long total and > 0)
        {
            float from = wave.X + (float)(columns * (double)_selectionStart / total);
            float to = wave.X + (float)(columns * (double)_selectionEnd / total);
            ctx.FillRectangle(from, wave.Y, Math.Max(1, to - from), wave.Height, Tokens.Primary.Base.WithAlpha(56));
            ctx.FillRectangle(from, wave.Y, 1, wave.Height, Tokens.Primary.Base);
            ctx.FillRectangle(Math.Max(from, to - 1), wave.Y, 1, wave.Height, Tokens.Primary.Base);
        }

        float head = wave.X + Math.Min(played, columns - 1);
        ctx.FillRectangle(head, wave.Y, 1, wave.Height, Tokens.Foreground);
    }

    private void PaintCaption(IDrawingContext ctx, Rectangle contentArea)
    {
        float height = CaptionHeight;
        float y = contentArea.Y + contentArea.Height - height;
        string left = PositionText();
        string right = _info is null ? "" : FormatInfo(_info);
        float half = contentArea.Width / 2f;
        ThemeRenderer.DrawText(
            ctx,
            left,
            Tokens.Foreground,
            contentArea.X,
            y,
            half,
            height,
            Tokens.FontSizeSm,
            vAlign: 1,
            trim: true
        );
        ThemeRenderer.DrawText(
            ctx,
            right,
            Tokens.ForegroundMuted,
            contentArea.X + half,
            y,
            contentArea.Width - half,
            height,
            Tokens.FontSizeSm,
            hAlign: 2,
            vAlign: 1,
            trim: true
        );
    }

    // Each pixel column takes the envelope of the peak columns under it.
    private void Resample(WaveformPeaks peaks, int columns)
    {
        if (_columnsWidth == columns)
            return;
        _columnsWidth = columns;
        _columnMinimum = new float[peaks.Lanes * columns];
        _columnMaximum = new float[peaks.Lanes * columns];
        for (int lane = 0; lane < peaks.Lanes; lane++)
        {
            ReadOnlySpan<float> minimum = peaks.Minimum(lane);
            ReadOnlySpan<float> maximum = peaks.Maximum(lane);
            for (int x = 0; x < columns; x++)
            {
                int first = (int)((long)x * peaks.Columns / columns);
                int last = Math.Max(first, (int)((long)(x + 1) * peaks.Columns / columns) - 1);
                float low = float.PositiveInfinity;
                float high = float.NegativeInfinity;
                for (int column = first; column <= last; column++)
                {
                    low = Math.Min(low, minimum[column]);
                    high = Math.Max(high, maximum[column]);
                }
                _columnMinimum[lane * columns + x] = low;
                _columnMaximum[lane * columns + x] = high;
            }
        }
    }

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        Invalidate();
    }
}
