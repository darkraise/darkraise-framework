using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Darkraise.AutomationHelper.Models;
using Darkraise.AutomationHelper.Services;
using Darkraise.AutomationHelper.Windows;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.AutomationHelper.ViewModels;

public class ColorPickerViewModel : DarkraiseScreen
{
    string _colorHex = "";
    string _colorRgb = "";
    int _pixelX;
    int _pixelY;
    string _generatedCode = "";
    byte _colorR;
    byte _colorG;
    byte _colorB;
    SolidColorBrush _swatchBrush = new(Colors.Transparent);
    PickedColor? _selectedRecentColor;

    public ColorPickerViewModel()
    {
        DisplayName = "Color Picker";

        PickColorCommand = new RelayCommand(PickColor);
        CopyHexCommand = new RelayCommand(CopyHex);
        CopyCodeCommand = new RelayCommand(CopyCode);
    }

    public ICommand PickColorCommand { get; }
    public ICommand CopyHexCommand { get; }
    public ICommand CopyCodeCommand { get; }

    public string ColorHex
    {
        get => _colorHex;
        set
        {
            _colorHex = value;
            NotifyOfPropertyChange();
        }
    }
    public string ColorRgb
    {
        get => _colorRgb;
        set
        {
            _colorRgb = value;
            NotifyOfPropertyChange();
        }
    }
    public int PixelX
    {
        get => _pixelX;
        set
        {
            _pixelX = value;
            NotifyOfPropertyChange();
        }
    }
    public int PixelY
    {
        get => _pixelY;
        set
        {
            _pixelY = value;
            NotifyOfPropertyChange();
        }
    }
    public string GeneratedCode
    {
        get => _generatedCode;
        set
        {
            _generatedCode = value;
            NotifyOfPropertyChange();
        }
    }
    public byte ColorR
    {
        get => _colorR;
        set
        {
            _colorR = value;
            NotifyOfPropertyChange();
        }
    }
    public byte ColorG
    {
        get => _colorG;
        set
        {
            _colorG = value;
            NotifyOfPropertyChange();
        }
    }
    public byte ColorB
    {
        get => _colorB;
        set
        {
            _colorB = value;
            NotifyOfPropertyChange();
        }
    }
    public SolidColorBrush SwatchBrush
    {
        get => _swatchBrush;
        set
        {
            _swatchBrush = value;
            NotifyOfPropertyChange();
        }
    }

    public ObservableCollection<PickedColor> RecentColors { get; } = [];

    public PickedColor? SelectedRecentColor
    {
        get => _selectedRecentColor;
        set
        {
            _selectedRecentColor = value;
            NotifyOfPropertyChange();
            SelectRecentColor(value);
        }
    }

    public void PickColor()
    {
        var result = NativePointColorPicker.ShowDialog();
        if (result is null)
            return;

        var point = result.Value.Point;
        PixelX = point.X;
        PixelY = point.Y;

        var color = PixelColor.FromArgb((int)result.Value.Argb);

        ColorR = color.R;
        ColorG = color.G;
        ColorB = color.B;
        ColorHex = color.ToString();
        ColorRgb = $"({color.R}, {color.G}, {color.B})";
        SwatchBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(color.R, color.G, color.B));

        var picked = new PickedColor { Color = color, Position = point };
        RecentColors.Insert(0, picked);

        var codeGen = new CodeGenerator();
        GeneratedCode = codeGen.GenerateGetPixel(point.X, point.Y);
    }

    public void SelectColorFromPoint(int x, int y, uint argb)
    {
        PixelX = x;
        PixelY = y;

        var color = PixelColor.FromArgb((int)argb);

        ColorR = color.R;
        ColorG = color.G;
        ColorB = color.B;
        ColorHex = color.ToString();
        ColorRgb = $"({color.R}, {color.G}, {color.B})";
        SwatchBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(color.R, color.G, color.B));

        var picked = new PickedColor { Color = color, Position = new AutoPoint(x, y) };
        RecentColors.Insert(0, picked);

        var codeGen = new CodeGenerator();
        GeneratedCode = codeGen.GenerateGetPixel(x, y);
    }

    public void CopyCode()
    {
        if (!string.IsNullOrEmpty(GeneratedCode))
            Clipboard.SetText(GeneratedCode);
    }

    public void CopyHex()
    {
        if (!string.IsNullOrEmpty(ColorHex))
            Clipboard.SetText(ColorHex);
    }

    public void SelectRecentColor(PickedColor? color)
    {
        if (color is null)
            return;

        PixelX = color.Position.X;
        PixelY = color.Position.Y;
        ColorR = color.Color.R;
        ColorG = color.Color.G;
        ColorB = color.Color.B;
        ColorHex = color.Hex;
        ColorRgb = color.Rgb;
        SwatchBrush = color.SwatchBrush;

        var codeGen = new CodeGenerator();
        GeneratedCode = codeGen.GenerateGetPixel(color.Position.X, color.Position.Y);
    }
}
