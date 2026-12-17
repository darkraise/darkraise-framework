namespace Darkraise.Win32UI.Controls;

using System.Globalization;
using Darkraise.Audio;
using Darkraise.Win32UI.Audio;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Shows a <see cref="Spectrogram"/>: time left to right, frequency upward on a logarithmic scale, the level as a colour
/// from the background (silence, <see cref="FloorDb"/>) through violet and orange to pale yellow (full scale), with the
/// frequencies marked on the left and, given a player, its playhead. A selected range of frames is shaded as the
/// waveform shades it.
/// </summary>
public class SpectrogramView : Control, IQuietFrameTickable
{
    private const int DefaultWidth = 480;
    private const int DefaultHeight = 120;

    [ThemeExempt("A spectrogram's heat scale is data, not chrome: it reads the same in every theme.")]
    private static readonly (float At, Color Color)[] Palette =
    [
        (0f, new Color(0, 0, 0, 0)),
        (0.2f, new Color(28, 12, 68)),
        (0.45f, new Color(120, 28, 120)),
        (0.7f, new Color(222, 74, 60)),
        (0.88f, new Color(252, 166, 54)),
        (1f, new Color(252, 248, 190)),
    ];

    private Spectrogram? _spectrogram;
    private byte[]? _pixels;
    private string _message = "No audio";
    private AudioPlayer? _player;
    private long _frameCount;
    private long _selectionStart;
    private long _selectionEnd;
    private bool _registered;
    private bool _lastTickChanged;
    private int _seenPixel = -1;

    /// <summary>Creates an empty view.</summary>
    public SpectrogramView()
    {
        UsesBoxModel = true;
    }

    /// <summary>The level drawn as silence, in dB of full scale.</summary>
    public float FloorDb { get; set; } = -96;

    /// <summary>The spectrogram shown, or null.</summary>
    public Spectrogram? Spectrogram => _spectrogram;

    /// <summary>The player whose playhead is drawn; the view does not own it.</summary>
    public AudioPlayer? Player
    {
        get => _player;
        set
        {
            _player = value;
            if (value is not null)
                RegisterTick();
            Invalidate();
        }
    }

    /// <inheritdoc />
    public override Size MeasureOverride(Size available) =>
        new(
            HasExplicitWidth ? AuthoredWidth : Math.Min(DefaultWidth, available.Width),
            HasExplicitHeight ? AuthoredHeight : Math.Min(DefaultHeight, available.Height)
        );

    bool IQuietFrameTickable.LastTickChangedVisuals => _lastTickChanged;

    /// <summary>Shows <paramref name="spectrogram"/> of a clip of <paramref name="frameCount"/> frames.</summary>
    /// <param name="spectrogram">The spectrogram.</param>
    /// <param name="frameCount">The clip's frames, to place the playhead and the selection.</param>
    public void SetSpectrogram(Spectrogram spectrogram, long frameCount)
    {
        ArgumentNullException.ThrowIfNull(spectrogram);
        _spectrogram = spectrogram;
        _frameCount = frameCount;
        _pixels = Render(spectrogram, FloorDb);
        Invalidate();
    }

    /// <summary>Shows a line of text instead of a spectrogram ("Reading…", a failure, "No audio").</summary>
    /// <param name="message">The text.</param>
    public void SetMessage(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        _spectrogram = null;
        _pixels = null;
        _message = message;
        Invalidate();
    }

    /// <summary>Shades frames <paramref name="start"/> up to <paramref name="end"/>; equal ends shade nothing.</summary>
    /// <param name="start">The first frame.</param>
    /// <param name="end">The frame after the last.</param>
    public void SetSelection(long start, long end)
    {
        (_selectionStart, _selectionEnd) = (start, end);
        Invalidate();
    }

    private static byte[] Render(Spectrogram spectrogram, float floor)
    {
        int width = spectrogram.Columns;
        int height = spectrogram.Rows;
        var pixels = new byte[width * height * 4];
        for (int row = 0; row < height; row++)
        {
            int y = height - 1 - row;
            for (int column = 0; column < width; column++)
            {
                float t = Math.Clamp((spectrogram.Level(column, row) - floor) / -floor, 0, 1);
                Color c = ColorAt(t);
                int at = ((y * width) + column) * 4;
                // Premultiplied BGRA.
                pixels[at] = (byte)(c.B * c.A / 255);
                pixels[at + 1] = (byte)(c.G * c.A / 255);
                pixels[at + 2] = (byte)(c.R * c.A / 255);
                pixels[at + 3] = c.A;
            }
        }

        return pixels;
    }

    private static Color ColorAt(float t)
    {
        for (int i = 1; i < Palette.Length; i++)
        {
            if (t <= Palette[i].At)
            {
                (float a, Color from) = Palette[i - 1];
                (float b, Color to) = Palette[i];
                float f = (t - a) / (b - a);
                return new Color(
                    (byte)(from.R + ((to.R - from.R) * f)),
                    (byte)(from.G + ((to.G - from.G) * f)),
                    (byte)(from.B + ((to.B - from.B) * f)),
                    (byte)(from.A + ((to.A - from.A) * f))
                );
            }
        }

        return Palette[^1].Color;
    }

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

        int pixel = HeadPixel(player.Position, Width);
        if (pixel != _seenPixel)
        {
            _seenPixel = pixel;
            _lastTickChanged = true;
            Invalidate();
        }
    }

    private int HeadPixel(long frame, float width) =>
        _frameCount > 0 ? (int)(width * Math.Min(frame, _frameCount) / _frameCount) : 0;

    /// <inheritdoc />
    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        if (_player is not null)
            RegisterTick();
        if (_pixels is null || _spectrogram is not { } spectrogram)
        {
            ThemeRenderer.DrawText(
                ctx,
                _message,
                Tokens.ForegroundMuted,
                contentArea.X,
                contentArea.Y,
                contentArea.Width,
                contentArea.Height,
                Tokens.FontSizeMd,
                Tokens.FontWeightNormal,
                hAlign: 1,
                vAlign: 1,
                wordWrap: true
            );
            return;
        }

        ctx.DrawImageData(
            _pixels,
            spectrogram.Columns,
            spectrogram.Rows,
            contentArea.X,
            contentArea.Y,
            contentArea.Width,
            contentArea.Height,
            BitmapInterpolation.Linear
        );

        // Frequency marks: 100 Hz, 1 kHz and 10 kHz where they fall inside the range shown.
        foreach (double hz in (double[])[50, 100, 200, 500, 1000, 2000, 5000, 10000, 20000])
        {
            if (hz <= spectrogram.MinFrequency || hz >= spectrogram.MaxFrequency)
                continue;
            double fraction =
                Math.Log(hz / spectrogram.MinFrequency) / Math.Log(spectrogram.MaxFrequency / spectrogram.MinFrequency);
            float y = contentArea.Y + contentArea.Height - (float)(fraction * contentArea.Height);
            ctx.FillRectangle(contentArea.X, y, 6, 1, Tokens.ForegroundMuted);
            string label =
                hz >= 1000
                    ? string.Create(CultureInfo.InvariantCulture, $"{hz / 1000:0.#}k")
                    : string.Create(CultureInfo.InvariantCulture, $"{hz:0}");
            ThemeRenderer.DrawText(
                ctx,
                label,
                Tokens.ForegroundMuted,
                contentArea.X + 8,
                y - Tokens.FontSizeSm,
                60,
                Tokens.FontSizeSm * 2,
                Tokens.FontSizeSm,
                vAlign: 1
            );
        }

        if (_selectionEnd > _selectionStart && _frameCount > 0)
        {
            float from = contentArea.X + (float)(contentArea.Width * (double)_selectionStart / _frameCount);
            float to = contentArea.X + (float)(contentArea.Width * (double)_selectionEnd / _frameCount);
            ctx.FillRectangle(from, contentArea.Y, Math.Max(1, to - from), contentArea.Height, Tokens.Primary.Base.WithAlpha(40));
        }

        if (_player is { } player)
        {
            float x = contentArea.X + HeadPixel(player.Position, contentArea.Width);
            ctx.FillRectangle(x, contentArea.Y, 1, contentArea.Height, Tokens.Foreground);
        }
    }

    /// <inheritdoc />
    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        Invalidate();
    }
}
