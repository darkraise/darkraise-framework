using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Darkraise.WpfEx.Controls;

/// <summary>
/// A theme-aware icon control that renders built-in icons from <see cref="IconKind"/>
/// or custom geometries via <see cref="GeometryKey"/>.
/// </summary>
public class DarkraiseIcon : Control
{
    /// <summary>
    /// Identifies the <see cref="Kind"/> dependency property.
    /// </summary>
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind),
        typeof(IconKind),
        typeof(DarkraiseIcon),
        new FrameworkPropertyMetadata(IconKind.None, OnKindChanged)
    );

    /// <summary>
    /// Identifies the <see cref="Size"/> dependency property.
    /// </summary>
    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(
        nameof(Size),
        typeof(double),
        typeof(DarkraiseIcon),
        new FrameworkPropertyMetadata(16.0, null, CoerceSize)
    );

    /// <summary>
    /// Identifies the <see cref="StrokeThickness"/> dependency property.
    /// </summary>
    public static readonly DependencyProperty StrokeThicknessProperty = DependencyProperty.Register(
        nameof(StrokeThickness),
        typeof(double),
        typeof(DarkraiseIcon),
        new FrameworkPropertyMetadata(1.5)
    );

    /// <summary>
    /// Identifies the <see cref="IsFilled"/> dependency property.
    /// </summary>
    public static readonly DependencyProperty IsFilledProperty = DependencyProperty.Register(
        nameof(IsFilled),
        typeof(bool),
        typeof(DarkraiseIcon),
        new FrameworkPropertyMetadata(false)
    );

    /// <summary>
    /// Identifies the <see cref="GeometryKey"/> dependency property.
    /// </summary>
    public static readonly DependencyProperty GeometryKeyProperty = DependencyProperty.Register(
        nameof(GeometryKey),
        typeof(string),
        typeof(DarkraiseIcon),
        new FrameworkPropertyMetadata(null, OnGeometryKeyChanged)
    );

    /// <summary>
    /// Identifies the <see cref="Data"/> dependency property.
    /// </summary>
    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(
        nameof(Data),
        typeof(Geometry),
        typeof(DarkraiseIcon),
        new FrameworkPropertyMetadata(null)
    );

    static DarkraiseIcon()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(DarkraiseIcon), new FrameworkPropertyMetadata(typeof(DarkraiseIcon)));
    }

    /// <summary>
    /// Gets or sets the built-in icon kind. Ignored when <see cref="GeometryKey"/> is set.
    /// </summary>
    public IconKind Kind
    {
        get => (IconKind)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    /// <summary>
    /// Gets or sets the icon size (width and height in device-independent pixels).
    /// </summary>
    public double Size
    {
        get => (double)GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    /// <summary>
    /// Gets or sets the stroke thickness of the icon path.
    /// </summary>
    public double StrokeThickness
    {
        get => (double)GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    /// <summary>
    /// Gets or sets whether the icon is rendered as a filled shape instead of stroked.
    /// </summary>
    public bool IsFilled
    {
        get => (bool)GetValue(IsFilledProperty);
        set => SetValue(IsFilledProperty, value);
    }

    /// <summary>
    /// Gets or sets a resource key to look up a custom <see cref="Geometry"/> from resources.
    /// When set, takes precedence over <see cref="Kind"/>.
    /// </summary>
    public string? GeometryKey
    {
        get => (string?)GetValue(GeometryKeyProperty);
        set => SetValue(GeometryKeyProperty, value);
    }

    /// <summary>
    /// Gets the resolved geometry data that the template binds to.
    /// </summary>
    public Geometry? Data
    {
        get => (Geometry?)GetValue(DataProperty);
        private set => SetValue(DataProperty, value);
    }

    private static void OnKindChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var icon = (DarkraiseIcon)d;
        icon.UpdateData();
    }

    private static void OnGeometryKeyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var icon = (DarkraiseIcon)d;
        icon.UpdateData();
    }

    private static object CoerceSize(DependencyObject d, object baseValue)
    {
        var value = (double)baseValue;
        return value < 0 ? 0.0 : value;
    }

    private static readonly ConcurrentDictionary<IconKind, Geometry> s_geometryCache = new();

    private static Geometry? GetOrCreateGeometry(IconKind kind)
    {
        if (kind == IconKind.None)
            return null;

        var cached = s_geometryCache.GetOrAdd(
            kind,
            static k =>
            {
                var pathData = IconData.GetPathData(k);
                if (pathData is null)
                    return Geometry.Empty;

                try
                {
                    var geometry = Geometry.Parse(pathData);
                    geometry.Freeze();
                    return geometry;
                }
                catch (FormatException ex)
                {
                    // An unparsable path is a data problem in one icon; letting it escape kills
                    // the whole visual tree that happened to contain it.
                    System.Diagnostics.Trace.TraceWarning($"Icon '{k}' has invalid path data: {ex.Message}");
                    return Geometry.Empty;
                }
            }
        );

        return cached == Geometry.Empty ? null : cached;
    }

    private void UpdateData()
    {
        if (!string.IsNullOrEmpty(GeometryKey))
        {
            Data = TryFindResource(GeometryKey) as Geometry;
            return;
        }

        Data = GetOrCreateGeometry(Kind);
    }
}
