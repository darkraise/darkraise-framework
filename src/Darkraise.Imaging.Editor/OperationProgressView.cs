using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor;

using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>
/// The operation the progress UI shows: the newest entry of <see cref="OperationTracker.Running"/>, followed
/// through its own change notifications so a fraction reported later reaches the screen.
/// </summary>
internal sealed class OperationProgressSource
{
    private const byte UnknownFractionAlpha = 96;

    private readonly OperationTracker _tracker;
    private RunningOperation? _current;
    private bool _stopped;

    public OperationProgressSource(OperationTracker tracker)
    {
        ArgumentNullException.ThrowIfNull(tracker);
        _tracker = tracker;
        _tracker.Running.CollectionChanged += OnRunningChanged;
        _current = Newest();
        if (_current is not null)
            _current.PropertyChanged += OnOperationChanged;
    }

    public RunningOperation? Current => _current;

    public event Action? Changed;

    public static string PercentText(double? fraction) =>
        fraction is { } f
            ? string.Create(CultureInfo.InvariantCulture, $"{(int)Math.Round(Math.Clamp(f, 0.0, 1.0) * 100.0)}%")
            : "";

    /// <summary>How far the line or the bar fills: clamped, and the whole width while the fraction is unknown.</summary>
    public static float FilledWidth(double? fraction, float available) =>
        fraction is { } f ? (float)(Math.Clamp(f, 0.0, 1.0) * available) : available;

    /// <summary>The fill's colour: the accent, dimmed while the fraction is unknown and the fill spans the whole width.</summary>
    public static Color FillColor(Color accent, double? fraction) =>
        fraction is null ? accent.WithAlpha(UnknownFractionAlpha) : accent;

    /// <summary>The Cancel button both halves of spec §7.5 show: it cancels whatever operation is on screen.</summary>
    public Button CreateCancelButton() =>
        new()
        {
            Icon = IconKind.X,
            Variant = ButtonVariant.Ghost,
            Width = EditorMetrics.SmallIconButton,
            Height = EditorMetrics.SmallIconButton,
            IconSize = EditorMetrics.SmallGlyph,
            Command = new RelayCommand(() => Current?.Cancel()),
        };

    /// <summary>Stops following the tracker. Not IDisposable: its owners are controls, which release it in Detach.</summary>
    public void Stop()
    {
        if (_stopped)
            return;
        _stopped = true;
        _tracker.Running.CollectionChanged -= OnRunningChanged;
        if (_current is not null)
            _current.PropertyChanged -= OnOperationChanged;
        _current = null;
    }

    private RunningOperation? Newest() => _tracker.Running.Count > 0 ? _tracker.Running[^1] : null;

    private void OnRunningChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        var next = Newest();
        if (!ReferenceEquals(_current, next))
        {
            if (_current is not null)
                _current.PropertyChanged -= OnOperationChanged;
            _current = next;
            if (_current is not null)
                _current.PropertyChanged += OnOperationChanged;
        }
        Changed?.Invoke();
    }

    private void OnOperationChanged(object? sender, PropertyChangedEventArgs e) => Changed?.Invoke();
}

/// <summary>
/// The canvas-top half of spec §7.5: a 2 px accent line across the canvas, as long as the operation is done
/// (the whole width, dimmed, while the fraction is unknown), and a capsule below it (the padding clears the line) naming the operation with
/// its percentage and a Cancel button. Hosted in the canvas overlay layer (spec §5.6), so it has no background
/// and takes no press itself: only Cancel is hit-visible.
/// </summary>
public sealed class OperationProgressOverlay : StackPanel
{
    private readonly OperationProgressSource _source;
    private readonly Label _name;
    private readonly Label _percent;
    private double? _fraction;

    public OperationProgressOverlay(OperationTracker tracker)
    {
        _source = new OperationProgressSource(tracker);
        IsHitTestVisible = false;
        Align = StackAlign.Center;
        Padding = new Padding(Tokens.SpacingSm);

        _name = new Label { FontSizeKind = FontSize.Sm, IsHitTestVisible = false };
        _percent = new Label
        {
            FontSizeKind = FontSize.Sm,
            TextColor = ThemeColor.Muted,
            IsHitTestVisible = false,
        };
        CancelButton = _source.CreateCancelButton();
        Capsule = new ProgressCapsule { IsHitTestVisible = false, Padding = new Padding(Tokens.SpacingSm, Tokens.SpacingXs) };
        Capsule.Add(_name);
        Capsule.Add(_percent);
        Capsule.Add(CancelButton);
        Add(Capsule);

        _source.Changed += Refresh;
        Refresh();
    }

    /// <summary>The operation on screen, or null while nothing runs.</summary>
    internal RunningOperation? Shown => _source.Current;

    internal string NameText => _name.Text;

    internal string PercentText => _percent.Text;

    internal double? Fraction => _fraction;

    internal Button CancelButton { get; }

    internal Inline Capsule { get; }

    /// <summary>
    /// Puts the overlay piece across the top of <paramref name="overlay"/>, or nothing when the host draws
    /// its own progress (<see cref="EditorSessionOptions.DrawOperationProgress"/> false). The overlay
    /// arranges absolutely, as every floating piece of chrome in it does.
    /// </summary>
    public static IDisposable AttachTo(Panel overlay, OperationTracker tracker, bool draw)
    {
        ArgumentNullException.ThrowIfNull(overlay);
        ArgumentNullException.ThrowIfNull(tracker);
        if (!draw)
            return new Detacher(() => { });
        var layout =
            overlay.Layout as CanvasLayout
            ?? throw new InvalidOperationException("The canvas overlay must arrange its chrome with a CanvasLayout.");
        var piece = new OperationProgressOverlay(tracker);
        layout.SetPosition(piece, left: 0, top: 0, right: 0);
        overlay.Add(piece);
        return new Detacher(() =>
        {
            piece.Detach();
            overlay.Remove(piece);
        });
    }

    /// <summary>
    /// The accent line for a fraction, in the piece's border box: from its top-left corner, as long as
    /// <see cref="OperationProgressSource.FilledWidth"/> says, <see cref="EditorMetrics.ProgressLine"/> tall.
    /// </summary>
    internal static (float X, float Y, float Width, float Height) LineRect(double? fraction, int width) =>
        (0, 0, OperationProgressSource.FilledWidth(fraction, width), EditorMetrics.ProgressLine);

    public void Detach()
    {
        _source.Changed -= Refresh;
        _source.Stop();
        Visible = false;
    }

    protected override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        base.OnPaintContent(ctx, contentArea);
        if (_source.Current is null)
            return;
        var color = OperationProgressSource.FillColor(Tokens.Primary.Base, _fraction);
        // The piece's border box, not the padded content box: the line runs edge to edge along the canvas top.
        var (x, y, w, h) = LineRect(_fraction, Width);
        ctx.FillRectangle(x, y, w, h, color);
    }

    private void Refresh()
    {
        var current = _source.Current;
        Visible = current is not null;
        _fraction = current?.Fraction;
        _name.Text = current?.Name ?? "";
        _percent.Text = OperationProgressSource.PercentText(current?.Fraction);
        CancelButton.Visible = current is { CanCancel: true };
        Invalidate();
    }

    /// <summary>The capsule's translucent plate, read from the theme at paint so a theme change reaches it.</summary>
    private sealed class ProgressCapsule : Inline
    {
        private const byte PlateAlpha = 230;

        protected override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
        {
            ctx.FillRoundedRect(
                contentArea.X,
                contentArea.Y,
                contentArea.Width,
                contentArea.Height,
                contentArea.Height / 2f,
                Tokens.SurfaceOverlay.WithAlpha(PlateAlpha)
            );
            base.OnPaintContent(ctx, contentArea);
        }
    }

    private sealed class Detacher(Action detach) : IDisposable
    {
        private Action? _detach = detach;

        public void Dispose() => Interlocked.Exchange(ref _detach, null)?.Invoke();
    }
}

/// <summary>The status-line half of spec §7.5: the operation's name, a 120 px bar, its percentage and Cancel.</summary>
public sealed class OperationProgressStatusCell : Inline
{
    private readonly OperationProgressSource _source;
    private readonly Label _name;
    private readonly Label _percent;

    public OperationProgressStatusCell(OperationTracker tracker)
    {
        _source = new OperationProgressSource(tracker);
        _name = new Label { FontSizeKind = FontSize.Sm };
        Bar = new OperationProgressBar();
        _percent = new Label { FontSizeKind = FontSize.Sm, TextColor = ThemeColor.Muted };
        CancelButton = _source.CreateCancelButton();
        Add(_name);
        Add(Bar);
        Add(_percent);
        Add(CancelButton);
        _source.Changed += Refresh;
        Refresh();
    }

    internal string NameText => _name.Text;

    internal string PercentText => _percent.Text;

    internal OperationProgressBar Bar { get; }

    internal Button CancelButton { get; }

    public void Detach()
    {
        _source.Changed -= Refresh;
        _source.Stop();
        Visible = false;
    }

    private void Refresh()
    {
        var current = _source.Current;
        Visible = current is not null;
        _name.Text = current?.Name ?? "";
        _percent.Text = OperationProgressSource.PercentText(current?.Fraction);
        Bar.Fraction = current?.Fraction;
        CancelButton.Visible = current is { CanCancel: true };
    }
}

/// <summary>A flat bar: the sunken track, filled in the accent to the fraction, or dimmed across while unknown.</summary>
public sealed class OperationProgressBar : Control
{
    private double? _fraction;

    public OperationProgressBar()
    {
        Width = EditorMetrics.ProgressBarWidth;
        Height = EditorMetrics.ProgressBarHeight;
        IsHitTestVisible = false;
    }

    public double? Fraction
    {
        get => _fraction;
        set
        {
            if (_fraction == value)
                return;
            _fraction = value;
            Invalidate();
        }
    }

    protected override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        float radius = contentArea.Height / 2f;
        ctx.FillRoundedRect(contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height, radius, Tokens.SurfaceSunken);
        var color = OperationProgressSource.FillColor(Tokens.Primary.Base, _fraction);
        float width = OperationProgressSource.FilledWidth(_fraction, contentArea.Width);
        if (width > 0)
            ctx.FillRoundedRect(contentArea.X, contentArea.Y, width, contentArea.Height, radius, color);
    }
}
