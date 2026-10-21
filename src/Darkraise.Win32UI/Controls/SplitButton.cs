namespace Darkraise.Win32UI.Controls;

using System.Windows.Input;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;

/// <summary>The two visual weights of a <see cref="SplitButton"/>.</summary>
public enum SplitButtonVariant
{
    /// <summary>The solid accent fill, for a page's main verb.</summary>
    Primary,

    /// <summary>The bordered, tonal fill, for a prominent action that is not the page's main call to action.</summary>
    Secondary,
}

/// <summary>
/// A default action fused with a chevron that opens a menu of related alternatives (Save / Save As…).
/// The action segment acts on click and never opens the menu; the menu opens below the whole control,
/// aligned to its right edge.
/// </summary>
public sealed class SplitButton : ContainerControl
{
    private readonly ButtonGroup _group = new();
    private readonly Button _action = new();
    private readonly ChevronSegment _chevron;
    private readonly Tooltip _chevronTooltip;
    private SplitButtonVariant _variant = SplitButtonVariant.Primary;
    private bool _openedFromKeyboard;

    /// <summary>Creates a primary, medium split button with an empty menu.</summary>
    public SplitButton()
    {
        _chevron = new ChevronSegment(this) { Icon = IconKind.ChevronDown };
        _group.Add(_action);
        _group.Add(_chevron);
        Add(_group);

        Menu = new DropdownMenu
        {
            Target = this,
            AttachTriggerEvents = false,
            Placement = PopoverPlacement.BottomEnd,
        };
        Menu.Opened += () => _chevron.HoldsPressed = true;
        Menu.Closed += OnMenuClosed;

        _action.Click += () => base.OnClick();
        _chevron.Click += () => OpenMenu(keyboard: false);
        _chevronTooltip = new Tooltip { Target = _chevron, Text = "More options" };
        ApplyVariant();
        ApplySize();
    }

    /// <summary>The default action's label.</summary>
    public string Text
    {
        get => _action.Text;
        set => _action.Text = value;
    }

    /// <summary>The optional icon shown before the action's label.</summary>
    public IconKind? Icon
    {
        get => _action.Icon;
        set => _action.Icon = value;
    }

    /// <summary>The visual weight applied to both segments.</summary>
    public SplitButtonVariant Variant
    {
        get => _variant;
        set
        {
            _variant = value;
            ApplyVariant();
        }
    }

    /// <summary>The size applied to both segments; the chevron is square at that size.</summary>
    public ButtonSize Size
    {
        get => _action.Size;
        set
        {
            _action.Size = value;
            ApplySize();
        }
    }

    /// <summary>Swaps the action segment to its spinner; the chevron stays live.</summary>
    public bool IsBusy
    {
        get => _action.IsBusy;
        set => _action.IsBusy = value;
    }

    /// <summary>The command the action segment runs when clicked.</summary>
    public ICommand? Command
    {
        get => _action.Command;
        set => _action.Command = value;
    }

    /// <summary>The chevron's tooltip, naming what it reveals.</summary>
    public string ChevronTooltip
    {
        get => _chevronTooltip.Text ?? "";
        set => _chevronTooltip.Text = value ?? "";
    }

    /// <summary>The alternatives; add rows with its AddItem and AddSeparator.</summary>
    public DropdownMenu Menu { get; }

    internal Button ActionForTest => _action;

    internal Button ChevronForTest => _chevron;

    internal Tooltip ChevronTooltipForTest => _chevronTooltip;

    internal void OpenMenu(bool keyboard)
    {
        if (!Enabled || Menu.IsOpen)
            return;
        _openedFromKeyboard = keyboard;
        Menu.IsOpen = true;
    }

    private void OnMenuClosed()
    {
        _chevron.HoldsPressed = false;
        if (_openedFromKeyboard && _chevron.Enabled)
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.SetFocus(_chevron, focusVisible: true);
        _openedFromKeyboard = false;
    }

    /// <inheritdoc />
    protected override void OnEnabledChanged()
    {
        _action.Enabled = Enabled;
        _chevron.Enabled = Enabled;
        if (!Enabled)
        {
            if (Menu.IsOpen)
                Menu.IsOpen = false;
            _chevron.HoldsPressed = false;
        }
    }

    /// <inheritdoc />
    protected override void OnDisposing()
    {
        Menu.Dispose();
        _chevronTooltip.Dispose();
        base.OnDisposing();
    }

    /// <inheritdoc />
    public override Size MeasureOverride(Size available)
    {
        var size = _group.Measure(available);
        return new Size(HasExplicitWidth ? AuthoredWidth : size.Width, HasExplicitHeight ? AuthoredHeight : size.Height);
    }

    /// <inheritdoc />
    public override void PerformLayout()
    {
        if (Width <= 0 || Height <= 0)
            return;
        _group.ArrangeOverride(new Rectangle(0, 0, Width, Height));
    }

    private void ApplyVariant()
    {
        var variant = _variant == SplitButtonVariant.Primary ? ButtonVariant.Primary : ButtonVariant.Secondary;
        _action.Variant = variant;
        _chevron.Variant = variant;
    }

    private void ApplySize()
    {
        _chevron.Size = _action.Size;
        _chevron.Width = _action.Size switch
        {
            ButtonSize.Sm => Tokens.CellSm,
            ButtonSize.Lg => Tokens.CellLg,
            _ => Tokens.Cell,
        };
        RequestHostLayout();
    }

    private sealed class ChevronSegment(SplitButton owner) : Button
    {
        protected internal override bool OnKeyDown(int keyCode)
        {
            if (keyCode is VirtualKeys.Down or VirtualKeys.AltDown or VirtualKeys.Return or VirtualKeys.Space)
            {
                owner.OpenMenu(keyboard: true);
                return true;
            }
            return base.OnKeyDown(keyCode);
        }
    }
}
