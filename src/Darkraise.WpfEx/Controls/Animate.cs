using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Darkraise.WpfEx.Controls;

/// <summary>
/// A wrapper control that applies a continuous animation to its child content.
/// Does not render any visual chrome itself.
/// </summary>
[TemplatePart(Name = PartRoot, Type = typeof(Border))]
public class Animate : ContentControl
{
    private const string PartRoot = "PART_Root";

    /// <summary>
    /// Identifies the <see cref="Type"/> dependency property.
    /// </summary>
    public static readonly DependencyProperty TypeProperty = DependencyProperty.Register(
        nameof(Type),
        typeof(AnimationType),
        typeof(Animate),
        new FrameworkPropertyMetadata(AnimationType.None, OnAnimationPropertyChanged)
    );

    /// <summary>
    /// Identifies the <see cref="IsActive"/> dependency property.
    /// </summary>
    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.Register(
        nameof(IsActive),
        typeof(bool),
        typeof(Animate),
        new FrameworkPropertyMetadata(true, OnAnimationPropertyChanged)
    );

    /// <summary>
    /// Identifies the <see cref="Duration"/> dependency property.
    /// </summary>
    public static readonly DependencyProperty DurationProperty = DependencyProperty.Register(
        nameof(Duration),
        typeof(TimeSpan?),
        typeof(Animate),
        new FrameworkPropertyMetadata(null, OnAnimationPropertyChanged)
    );

    private Border? _root;
    private Storyboard? _storyboard;

    static Animate()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(Animate), new FrameworkPropertyMetadata(typeof(Animate)));
    }

    /// <summary>
    /// Gets or sets the animation type.
    /// </summary>
    public AnimationType Type
    {
        get => (AnimationType)GetValue(TypeProperty);
        set => SetValue(TypeProperty, value);
    }

    /// <summary>
    /// Gets or sets whether the animation is running.
    /// </summary>
    public bool IsActive
    {
        get => (bool)GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    /// <summary>
    /// Gets or sets the duration of one animation cycle.
    /// When null, a default duration per animation type is used.
    /// </summary>
    public TimeSpan? Duration
    {
        get => (TimeSpan?)GetValue(DurationProperty);
        set => SetValue(DurationProperty, value);
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _root = GetTemplateChild(PartRoot) as Border;
        ApplyAnimation();
    }

    protected override void OnVisualParentChanged(DependencyObject oldParent)
    {
        base.OnVisualParentChanged(oldParent);
        if (VisualTreeHelper.GetParent(this) is null)
            StopAnimation();
    }

    private static void OnAnimationPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        ((Animate)d).ApplyAnimation();
    }

    private void ApplyAnimation()
    {
        StopAnimation();

        if (_root is null || Type == AnimationType.None || !IsActive)
            return;

        _storyboard = BuildStoryboard(Type, Duration);
        _storyboard.Begin(_root, true);
    }

    private void StopAnimation()
    {
        if (_storyboard is not null && _root is not null)
        {
            _storyboard.Stop(_root);
            _storyboard = null;
        }
    }

    private static Storyboard BuildStoryboard(AnimationType type, TimeSpan? customDuration) =>
        type switch
        {
            AnimationType.Spin => BuildSpin(customDuration ?? TimeSpan.FromSeconds(1)),
            AnimationType.Bounce => BuildBounce(customDuration ?? TimeSpan.FromSeconds(1)),
            AnimationType.Pulse => BuildPulse(customDuration ?? TimeSpan.FromSeconds(2)),
            AnimationType.Ping => BuildPing(customDuration ?? TimeSpan.FromSeconds(1)),
            _ => new Storyboard(),
        };

    private static Storyboard BuildSpin(TimeSpan duration)
    {
        var animation = new DoubleAnimation(0, 360, new Duration(duration)) { RepeatBehavior = RepeatBehavior.Forever };
        Storyboard.SetTargetProperty(
            animation,
            new PropertyPath("(UIElement.RenderTransform).(TransformGroup.Children)[1].(RotateTransform.Angle)")
        );

        var sb = new Storyboard();
        sb.Children.Add(animation);
        return sb;
    }

    private static Storyboard BuildBounce(TimeSpan duration)
    {
        var animation = new DoubleAnimationUsingKeyFrames
        {
            RepeatBehavior = RepeatBehavior.Forever,
            Duration = new Duration(duration),
        };

        // 0% — at rest
        animation.KeyFrames.Add(new SplineDoubleKeyFrame(0, KeyTime.FromPercent(0)));
        // 50% — up
        animation.KeyFrames.Add(new SplineDoubleKeyFrame(-6, KeyTime.FromPercent(0.5), new KeySpline(0.8, 0, 1, 1)));
        // 100% — back to rest
        animation.KeyFrames.Add(new SplineDoubleKeyFrame(0, KeyTime.FromPercent(1), new KeySpline(0, 0, 0.2, 1)));

        Storyboard.SetTargetProperty(
            animation,
            new PropertyPath("(UIElement.RenderTransform).(TransformGroup.Children)[2].(TranslateTransform.Y)")
        );

        var sb = new Storyboard();
        sb.Children.Add(animation);
        return sb;
    }

    private static Storyboard BuildPulse(TimeSpan duration)
    {
        var animation = new DoubleAnimation(1, 0.5, new Duration(TimeSpan.FromTicks(duration.Ticks / 2)))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
        };
        Storyboard.SetTargetProperty(animation, new PropertyPath("Opacity"));

        var sb = new Storyboard();
        sb.Children.Add(animation);
        return sb;
    }

    private static Storyboard BuildPing(TimeSpan duration)
    {
        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };

        var scaleX = new DoubleAnimation(1, 2.0, new Duration(duration))
        {
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = easing,
        };
        Storyboard.SetTargetProperty(
            scaleX,
            new PropertyPath("(UIElement.RenderTransform).(TransformGroup.Children)[0].(ScaleTransform.ScaleX)")
        );

        var scaleY = new DoubleAnimation(1, 2.0, new Duration(duration))
        {
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = easing,
        };
        Storyboard.SetTargetProperty(
            scaleY,
            new PropertyPath("(UIElement.RenderTransform).(TransformGroup.Children)[0].(ScaleTransform.ScaleY)")
        );

        var opacity = new DoubleAnimation(0.75, 0, new Duration(duration))
        {
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = easing,
        };
        Storyboard.SetTargetProperty(opacity, new PropertyPath("Opacity"));

        var sb = new Storyboard();
        sb.Children.Add(scaleX);
        sb.Children.Add(scaleY);
        sb.Children.Add(opacity);
        return sb;
    }
}
