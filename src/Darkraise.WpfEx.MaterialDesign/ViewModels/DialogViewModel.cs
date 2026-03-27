using System.Windows.Media;
using Darkraise.Mvvm;
using MaterialDesignThemes.Wpf;

namespace Darkraise.WpfEx.MaterialDesign.ViewModels;

/// <summary>
/// Base ViewModel for dialog content.
/// </summary>
public class DialogViewModel : DarkraiseScreen
{
    private PackIconKind _iconKind;

    /// <summary>
    /// Gets or sets the icon kind.
    /// </summary>
    public PackIconKind IconKind
    {
        get => _iconKind;
        set => Set(ref _iconKind, value);
    }

    private bool _showIcon;

    /// <summary>
    /// Gets or sets whether to show the icon.
    /// </summary>
    public bool ShowIcon
    {
        get => _showIcon;
        set => Set(ref _showIcon, value);
    }

    private Brush _iconColor = (Brush)DarkraiseApplication.Current!.Resources["MaterialDesign.Brush.Secondary"];

    /// <summary>
    /// Gets or sets the icon color.
    /// </summary>
    public Brush IconColor
    {
        get => _iconColor;
        set => Set(ref _iconColor, value);
    }

    private string _okContent = "OK";
    private string _cancelContent = "Cancel";

    /// <summary>
    /// Gets or sets the OK button content.
    /// </summary>
    public string OKButtonContent
    {
        get => _okContent;
        set => Set(ref _okContent, value);
    }

    /// <summary>
    /// Gets or sets the Cancel button content.
    /// </summary>
    public string CancelButtonContent
    {
        get => _cancelContent;
        set => Set(ref _cancelContent, value);
    }

    private bool _showOkButton = true;

    /// <summary>
    /// Gets or sets whether to show the OK button.
    /// </summary>
    public bool ShowOKButton
    {
        get => _showOkButton;
        set => Set(ref _showOkButton, value);
    }

    private bool _showCancelButton = true;

    /// <summary>
    /// Gets or sets whether to show the Cancel button.
    /// </summary>
    public bool ShowCancelButton
    {
        get => _showCancelButton;
        set => Set(ref _showCancelButton, value);
    }

    private bool _showAdditionalButton;

    /// <summary>
    /// Gets or sets whether to show the additional button.
    /// </summary>
    public bool ShowAdditionalButton
    {
        get => _showAdditionalButton;
        set => Set(ref _showAdditionalButton, value, nameof(ShowAdditionalButton));
    }

    private string? _additionalButtonContent;

    /// <summary>
    /// Gets or sets the additional button content.
    /// </summary>
    public string? AdditionalButtonContent
    {
        get => _additionalButtonContent;
        set => Set(ref _additionalButtonContent, value, nameof(AdditionalButtonContent));
    }
}
