using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Darkraise.Mvvm;

namespace Darkraise.WpfEx;

/// <summary>
/// A host control that displays in-window overlay modal dialogs.
/// Place this around your shell content; dialogs render as a dimmed overlay
/// with a centered card on top of the content.
/// </summary>
[TemplatePart(Name = PartOverlay, Type = typeof(Grid))]
[TemplatePart(Name = PartDimmer, Type = typeof(Border))]
[TemplatePart(Name = PartDialogContainer, Type = typeof(Border))]
[TemplatePart(Name = PartContentPresenter, Type = typeof(ContentPresenter))]
[TemplatePart(Name = PartCloseButton, Type = typeof(Button))]
public class OverlayDialogHost : ContentControl
{
    private const string PartOverlay = "PART_Overlay";
    private const string PartDimmer = "PART_Dimmer";
    private const string PartDialogContainer = "PART_DialogContainer";
    private const string PartContentPresenter = "PART_ContentPresenter";
    private const string PartCloseButton = "PART_CloseButton";
    private const string PartHeaderRow = "PART_HeaderRow";

    private static readonly TimeSpan DefaultAnimationDuration = TimeSpan.FromMilliseconds(180);

    private sealed record OverlayDialogEntry(object ViewModel, UIElement View, TaskCompletionSource<bool?> Tcs);

    private readonly Stack<OverlayDialogEntry> _stack = new();

    private Grid? _overlay;
    private Border? _dimmer;
    private Border? _dialogContainer;
    private ContentPresenter? _contentPresenter;
    private Button? _closeButton;
    private ScaleTransform? _cardScale;
    private bool _isAnimating;

    #region Dependency Properties

    private static readonly DependencyPropertyKey IsOpenPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(IsOpen),
        typeof(bool),
        typeof(OverlayDialogHost),
        new FrameworkPropertyMetadata(false)
    );

    /// <summary>
    /// Identifies the <see cref="IsOpen"/> dependency property.
    /// </summary>
    public static readonly DependencyProperty IsOpenProperty = IsOpenPropertyKey.DependencyProperty;

    /// <summary>
    /// Identifies the <see cref="CloseOnBackdropClick"/> dependency property.
    /// </summary>
    public static readonly DependencyProperty CloseOnBackdropClickProperty = DependencyProperty.Register(
        nameof(CloseOnBackdropClick),
        typeof(bool),
        typeof(OverlayDialogHost),
        new FrameworkPropertyMetadata(true)
    );

    /// <summary>
    /// Identifies the <see cref="ShowCloseButton"/> dependency property.
    /// </summary>
    public static readonly DependencyProperty ShowCloseButtonProperty = DependencyProperty.Register(
        nameof(ShowCloseButton),
        typeof(bool),
        typeof(OverlayDialogHost),
        new FrameworkPropertyMetadata(true)
    );

    private static readonly DependencyPropertyKey DialogTitlePropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(DialogTitle),
        typeof(string),
        typeof(OverlayDialogHost),
        new FrameworkPropertyMetadata(string.Empty)
    );

    /// <summary>
    /// Identifies the <see cref="DialogTitle"/> dependency property.
    /// </summary>
    public static readonly DependencyProperty DialogTitleProperty = DialogTitlePropertyKey.DependencyProperty;

    /// <summary>
    /// Identifies the <see cref="OverlayOpacity"/> dependency property.
    /// </summary>
    public static readonly DependencyProperty OverlayOpacityProperty = DependencyProperty.Register(
        nameof(OverlayOpacity),
        typeof(double),
        typeof(OverlayDialogHost),
        new FrameworkPropertyMetadata(0.6)
    );

    /// <summary>
    /// Gets whether a dialog is currently open.
    /// </summary>
    public bool IsOpen
    {
        get => (bool)GetValue(IsOpenProperty);
        private set => SetValue(IsOpenPropertyKey, value);
    }

    /// <summary>
    /// Gets or sets whether clicking the dimmed backdrop closes the dialog.
    /// </summary>
    public bool CloseOnBackdropClick
    {
        get => (bool)GetValue(CloseOnBackdropClickProperty);
        set => SetValue(CloseOnBackdropClickProperty, value);
    }

    /// <summary>
    /// Gets or sets whether the close button is shown on the dialog card.
    /// </summary>
    public bool ShowCloseButton
    {
        get => (bool)GetValue(ShowCloseButtonProperty);
        set => SetValue(ShowCloseButtonProperty, value);
    }

    /// <summary>
    /// Gets the title of the currently displayed dialog.
    /// </summary>
    public string DialogTitle
    {
        get => (string)GetValue(DialogTitleProperty);
        private set => SetValue(DialogTitlePropertyKey, value);
    }

    /// <summary>
    /// Gets or sets the opacity of the dimmed backdrop (0.0–1.0).
    /// </summary>
    public double OverlayOpacity
    {
        get => (double)GetValue(OverlayOpacityProperty);
        set => SetValue(OverlayOpacityProperty, value);
    }

    #endregion

    /// <summary>
    /// Gets the current <see cref="OverlayDialogHost"/> instance, if any.
    /// </summary>
    public static OverlayDialogHost? Current { get; private set; }

    static OverlayDialogHost()
    {
        DefaultStyleKeyProperty.OverrideMetadata(
            typeof(OverlayDialogHost),
            new FrameworkPropertyMetadata(typeof(OverlayDialogHost))
        );
    }

    public OverlayDialogHost()
    {
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        // Detach old handlers
        if (_dimmer is not null)
            _dimmer.MouseLeftButtonDown -= OnDimmerClick;
        if (_overlay is not null)
            _overlay.PreviewKeyDown -= OnOverlayPreviewKeyDown;
        if (_closeButton is not null)
            _closeButton.Click -= OnCloseButtonClick;

        _overlay = GetTemplateChild(PartOverlay) as Grid;
        _dimmer = GetTemplateChild(PartDimmer) as Border;
        _dialogContainer = GetTemplateChild(PartDialogContainer) as Border;
        _contentPresenter = GetTemplateChild(PartContentPresenter) as ContentPresenter;
        _closeButton = GetTemplateChild(PartCloseButton) as Button;

        // Replace the frozen template ScaleTransform with an animatable instance
        if (_dialogContainer is not null)
        {
            _cardScale = new ScaleTransform(1, 1);
            _dialogContainer.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);
            _dialogContainer.RenderTransform = _cardScale;
        }

        // Set up focus trapping on the dialog container
        if (_dialogContainer is not null)
        {
            KeyboardNavigation.SetTabNavigation(_dialogContainer, KeyboardNavigationMode.Cycle);
            KeyboardNavigation.SetDirectionalNavigation(_dialogContainer, KeyboardNavigationMode.Contained);
        }

        // Attach handlers
        if (_dimmer is not null)
            _dimmer.MouseLeftButtonDown += OnDimmerClick;
        if (_overlay is not null)
            _overlay.PreviewKeyDown += OnOverlayPreviewKeyDown;
        if (_closeButton is not null)
            _closeButton.Click += OnCloseButtonClick;
    }

    /// <summary>
    /// Shows a ViewModel as an overlay modal dialog and returns when it is closed.
    /// The view is resolved via <see cref="ViewLocator"/>.
    /// </summary>
    public Task<bool?> ShowAsync(object viewModel)
    {
        if (_overlay is null || _contentPresenter is null || _dialogContainer is null)
            throw new InvalidOperationException(
                "OverlayDialogHost template has not been applied. Ensure the control is in the visual tree."
            );

        if (_isAnimating)
            throw new InvalidOperationException("Cannot show a dialog while an animation is in progress.");

        var view = ViewLocator.LocateForModel(viewModel);
        if (view is FrameworkElement fe)
            fe.DataContext = viewModel;

        var tcs = new TaskCompletionSource<bool?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var entry = new OverlayDialogEntry(viewModel, view, tcs);

        // Wire close action and extract title
        if (viewModel is DarkraiseScreen screen)
        {
            screen.CloseAction = CloseDialog;
            DialogTitle = screen.DisplayName;
        }
        else if (viewModel is IScreen iscreen)
        {
            DialogTitle = iscreen.DisplayName;
        }
        else
        {
            DialogTitle = string.Empty;
        }

        _stack.Push(entry);
        _contentPresenter.Content = view;

        if (_stack.Count == 1)
        {
            // First dialog — show overlay with animation
            IsOpen = true;
            _overlay.Visibility = Visibility.Visible;
            AnimateOpen();
        }
        else
        {
            // Nested dialog — just swap content with a quick card animation
            AnimateCardIn();
        }

        // Activate ViewModel lifecycle
        if (viewModel is DarkraiseScreen s)
            _ = s.ActivateAsync();

        // Focus the dialog content after layout
        Dispatcher.BeginInvoke(
            DispatcherPriority.Input,
            () =>
            {
                _dialogContainer.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
            }
        );

        return tcs.Task;
    }

    private void CloseDialog(bool? result)
    {
        if (_stack.Count == 0 || _isAnimating)
            return;

        var entry = _stack.Peek();

        // Deactivate ViewModel
        if (entry.ViewModel is DarkraiseScreen screen)
        {
            screen.CloseAction = null;
            _ = screen.DeactivateAsync(close: true);
        }

        if (_stack.Count == 1)
        {
            // Last dialog — animate overlay out, then complete
            AnimateClose(() =>
            {
                // The host may have been unloaded mid-animation (flushing the stack);
                // only mutate state if this entry is still the live top of the stack.
                if (_stack.Count > 0 && ReferenceEquals(_stack.Peek(), entry))
                {
                    _stack.Pop();
                    _contentPresenter!.Content = null;
                    _overlay!.Visibility = Visibility.Collapsed;
                    IsOpen = false;
                }
                entry.Tcs.TrySetResult(result);
            });
        }
        else
        {
            // Nested — animate card out, restore previous dialog
            AnimateCardOut(() =>
            {
                if (_stack.Count > 0 && ReferenceEquals(_stack.Peek(), entry))
                    _stack.Pop();

                entry.Tcs.TrySetResult(result);

                if (_stack.TryPeek(out var previous))
                {
                    _contentPresenter!.Content = previous.View;
                    if (previous.ViewModel is IScreen prevScreen)
                        DialogTitle = prevScreen.DisplayName;
                    AnimateCardIn();

                    // Restore focus
                    Dispatcher.BeginInvoke(
                        DispatcherPriority.Input,
                        () =>
                        {
                            _dialogContainer!.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
                        }
                    );
                }
            });
        }
    }

    #region Animation

    private void AnimateOpen()
    {
        _isAnimating = true;
        var duration = new Duration(DefaultAnimationDuration);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        // Overlay fade in
        var overlayFade = new DoubleAnimation(0, 1, duration) { EasingFunction = ease };
        overlayFade.Completed += (_, _) => _isAnimating = false;

        // Card scale in
        if (_cardScale is not null)
        {
            var scaleAnim = new DoubleAnimation(0.92, 1.0, duration) { EasingFunction = ease };
            _cardScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
            _cardScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);
        }

        _overlay!.BeginAnimation(OpacityProperty, overlayFade);
    }

    private void AnimateClose(Action onCompleted)
    {
        _isAnimating = true;
        var duration = new Duration(DefaultAnimationDuration);
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };

        // Overlay fade out
        var overlayFade = new DoubleAnimation(1, 0, duration) { EasingFunction = ease };
        overlayFade.Completed += (_, _) =>
        {
            _isAnimating = false;
            // Clear animation to allow property to be set directly again
            _overlay!.BeginAnimation(OpacityProperty, null);
            _cardScale?.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _cardScale?.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            onCompleted();
        };

        // Card scale out
        if (_cardScale is not null)
        {
            var scaleAnim = new DoubleAnimation(1.0, 0.92, duration) { EasingFunction = ease };
            _cardScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
            _cardScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);
        }

        _overlay!.BeginAnimation(OpacityProperty, overlayFade);
    }

    private void AnimateCardIn()
    {
        if (_cardScale is null)
            return;

        _isAnimating = true;
        var duration = new Duration(TimeSpan.FromMilliseconds(140));
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        var scaleAnim = new DoubleAnimation(0.92, 1.0, duration) { EasingFunction = ease };
        scaleAnim.Completed += (_, _) => _isAnimating = false;

        _cardScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
        _cardScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);
    }

    private void AnimateCardOut(Action onCompleted)
    {
        if (_cardScale is null)
        {
            onCompleted();
            return;
        }

        _isAnimating = true;
        var duration = new Duration(TimeSpan.FromMilliseconds(140));
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };

        var scaleAnim = new DoubleAnimation(1.0, 0.92, duration) { EasingFunction = ease };
        scaleAnim.Completed += (_, _) =>
        {
            _isAnimating = false;
            _cardScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _cardScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            onCompleted();
        };

        _cardScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
        _cardScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);
    }

    #endregion

    #region Event Handlers

    private void OnLoaded(object sender, RoutedEventArgs e) => Current = this;

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (Current == this)
            Current = null;

        // A host leaving the visual tree can no longer run its close animations, so any
        // dialog left open would hang its ShowAsync awaiter forever. Complete them here,
        // running the same ViewModel teardown a normal close would.
        while (_stack.Count > 0)
        {
            var entry = _stack.Pop();

            if (entry.ViewModel is DarkraiseScreen screen)
            {
                screen.CloseAction = null;
                _ = screen.DeactivateAsync(close: true);
            }

            entry.Tcs.TrySetResult(null);
        }

        if (_contentPresenter is not null)
            _contentPresenter.Content = null;

        if (_overlay is not null)
        {
            _overlay.Visibility = Visibility.Collapsed;
            IsOpen = false;
        }

        _isAnimating = false;
    }

    private void OnCloseButtonClick(object sender, RoutedEventArgs e)
    {
        if (_stack.Count > 0 && !_isAnimating)
            CloseDialog(null);
    }

    private void OnDimmerClick(object sender, MouseButtonEventArgs e)
    {
        if (CloseOnBackdropClick && _stack.Count > 0 && !_isAnimating)
            CloseDialog(null);
    }

    private void OnOverlayPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _stack.Count > 0 && !_isAnimating)
        {
            CloseDialog(null);
            e.Handled = true;
        }
    }

    #endregion
}
