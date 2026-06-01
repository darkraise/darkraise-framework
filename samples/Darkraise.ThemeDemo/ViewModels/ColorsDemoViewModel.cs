using System.Windows.Input;
using System.Windows.Media;
using Darkraise.Mvvm;
using Darkraise.WpfEx;
using Darkraise.WpfEx.Theming;
using RelayCommand = Darkraise.Mvvm.RelayCommand;

namespace Darkraise.ThemeDemo.ViewModels;

public class ColorsDemoViewModel : DarkraiseScreen
{
    private AccentColor? _selectedAccent;
    private string _hexInput = "";
    private string _hexError = "";

    public ColorsDemoViewModel()
    {
        DisplayName = "Colors";
    }

    public IReadOnlyList<AccentColor> PresetColors => AccentColors.All;

    public AccentColor? SelectedAccent
    {
        get => _selectedAccent;
        private set => Set(ref _selectedAccent, value);
    }

    public string HexInput
    {
        get => _hexInput;
        set
        {
            if (Set(ref _hexInput, value))
                HexError = "";
        }
    }

    public string HexError
    {
        get => _hexError;
        private set => Set(ref _hexError, value);
    }

    public ICommand SelectColorCommand => new Darkraise.Mvvm.RelayCommand<AccentColor>(SelectColor);
    public ICommand ApplyHexCommand => new RelayCommand(ApplyHex);
    public ICommand ResetColorCommand => new RelayCommand(ResetColor);

    private void SelectColor(AccentColor? accent)
    {
        if (accent is null)
            return;
        SelectedAccent = accent;
        HexInput = FormatHex(accent.Value);
        DarkraiseTheme.SetPrimaryColor(accent.Value, accent.Foreground);
    }

    private void ApplyHex()
    {
        var hex = _hexInput.Trim();
        if (!hex.StartsWith('#'))
            hex = "#" + hex;

        try
        {
            var color = (Color)ColorConverter.ConvertFromString(hex);
            SelectedAccent = null;
            DarkraiseTheme.SetPrimaryColor(color);
            HexError = "";
        }
        catch
        {
            HexError = "Invalid hex color";
        }
    }

    private void ResetColor()
    {
        SelectedAccent = null;
        HexInput = "";
        HexError = "";
        DarkraiseTheme.ResetPrimaryColor();
    }

    private static string FormatHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
}
