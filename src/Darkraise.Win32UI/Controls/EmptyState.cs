namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>Icon size and colour of an <see cref="EmptyState"/>.</summary>
public enum EmptyStateKind
{
    /// <summary>A 20px outline icon in ForegroundMuted, for panes and lists.</summary>
    Functional,

    /// <summary>A 48px icon in ForegroundSubtle, for whole-page empty states.</summary>
    Illustrative,
}

/// <summary>
/// The invitation shown when a list, grid or pane has nothing to show: an icon, one line of what
/// belongs here, an optional hint, and the action that puts it there, centred and at most 360px wide.
/// It fades in over 180ms the first time it is arranged in a live window.
/// </summary>
public sealed class EmptyState : Panel, IFrameTickable
{
    internal const int MaxContentWidth = 360;
    private const float FunctionalIconSize = 20f;
    private const float IllustrativeIconSize = 48f;

    private readonly Icon _icon = new() { IsHitTestVisible = false, Visible = false };
    private readonly Label _text = new()
    {
        IsHitTestVisible = false,
        TextColor = ThemeColor.Muted,
        Wrap = true,
        HAlign = 1,
        MaxWidth = MaxContentWidth,
        Visible = false,
    };
    private readonly Label _hint = new()
    {
        IsHitTestVisible = false,
        TextColor = ThemeColor.Subtle,
        FontSizeKind = FontSize.Small,
        Wrap = true,
        HAlign = 1,
        MaxWidth = MaxContentWidth,
        Visible = false,
    };
    private readonly Button _action = new() { Variant = ButtonVariant.Secondary, Visible = false };
    private StackLayout? _defaultLayout;
    private EmptyStateKind _kind;
    private bool _entered;
    private bool _animating;
    private float _elapsedMs;

    /// <summary>Creates an empty state that stacks its glyph, title, description and actions in the centre.</summary>
    public EmptyState()
    {
        // Only the control's own stack follows the tokens: a layout the caller set stays.
        BindTokens(t =>
        {
            if (ReferenceEquals(Layout, _defaultLayout))
            {
                Layout = _defaultLayout = new StackLayout(Orientation.Vertical, t.SpacingSm)
                {
                    Align = StackAlign.Center,
                    Justify = StackJustify.Center,
                };
            }
            _action.Margin = Margin.Zero with { Top = t.SpacingMd - t.SpacingSm };
        });
        _action.Click += () => Action?.Invoke();
        Add(_icon);
        Add(_text);
        Add(_hint);
        Add(_action);
        ApplyKind();
    }

    /// <summary>Raised when the action button is clicked.</summary>
    public event Action? Action;

    /// <summary>The icon above the line; null shows none.</summary>
    public IconKind? Icon
    {
        get => _icon.Visible ? _icon.Kind : null;
        set
        {
            if (value is { } kind)
                _icon.Kind = kind;
            _icon.Visible = value is not null;
        }
    }

    /// <summary>One line of what belongs here.</summary>
    public string Text
    {
        get => _text.Text;
        set
        {
            _text.Text = value ?? "";
            _text.Visible = _text.Text.Length > 0;
        }
    }

    /// <summary>An optional second, quieter line.</summary>
    public string? Hint
    {
        get => _hint.Visible ? _hint.Text : null;
        set
        {
            _hint.Text = value ?? "";
            _hint.Visible = !string.IsNullOrEmpty(value);
        }
    }

    /// <summary>The action button's label; the button shows only when this is set.</summary>
    public string? ActionText
    {
        get => _action.Visible ? _action.Text : null;
        set
        {
            _action.Text = value ?? "";
            _action.Visible = !string.IsNullOrEmpty(value);
        }
    }

    /// <summary>Functional (20px muted icon) or Illustrative (48px subtle icon).</summary>
    public EmptyStateKind Kind
    {
        get => _kind;
        set
        {
            if (_kind == value)
                return;
            _kind = value;
            ApplyKind();
        }
    }

    internal Icon IconForTest => _icon;
    internal Label TextForTest => _text;
    internal Label HintForTest => _hint;
    internal Button ActionForTest => _action;
    internal bool IsAnimatingForTest => _animating;

    internal void StartEnterForTest() => StartEnter();

    internal void TickForTest(float deltaMs) => Tick(deltaMs);

    /// <summary>Arranges the stack and, the first time it is arranged in a window, starts the fade-in.</summary>
    /// <param name="bounds">The rectangle the control fills.</param>
    public override void ArrangeOverride(Rectangle bounds)
    {
        base.ArrangeOverride(bounds);
        if (_entered || OwnerWindow is null)
            return;
        _entered = true;
        var scheduler = OwnerWindow.FrameScheduler;
        if (scheduler is null || ThemeTokens.MotionOpenMs <= 0f)
        {
            Opacity = 1f;
            return;
        }
        StartEnter();
        TickScheduler = scheduler;
        scheduler.RegisterContinuous(this);
    }

    void IFrameTickable.OnFrameTick(float deltaMs) => Tick(deltaMs);

    private void StartEnter()
    {
        Opacity = 0f;
        _elapsedMs = 0f;
        _animating = true;
    }

    private void Tick(float deltaMs)
    {
        if (!_animating)
            return;
        _elapsedMs += deltaMs;
        float duration = ThemeTokens.MotionOpenMs;
        float raw = duration <= 0f ? 1f : MathF.Min(1f, _elapsedMs / duration);
        Opacity = Easing.Entrance(raw);
        if (raw < 1f)
            return;
        Opacity = 1f;
        _animating = false;
        TickScheduler?.UnregisterContinuous(this);
        TickScheduler = null;
    }

    private void ApplyKind()
    {
        bool illustrative = _kind == EmptyStateKind.Illustrative;
        _icon.IconSize = illustrative ? IllustrativeIconSize : FunctionalIconSize;
        _icon.Color = illustrative ? ThemeColor.Subtle : ThemeColor.Muted;
    }
}
