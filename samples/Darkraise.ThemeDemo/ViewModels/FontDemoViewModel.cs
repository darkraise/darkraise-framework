using System.Windows.Input;
using System.Windows.Media;
using Darkraise.Mvvm;
using Darkraise.WpfEx;
using RelayCommand = Darkraise.Mvvm.RelayCommand;

namespace Darkraise.ThemeDemo.ViewModels;

public class FontDemoViewModel : DarkraiseScreen
{
    private FontFamily _selectedFont;
    private FontFamily _selectedMonoFont;
    private string _previewText = "The quick brown fox jumps over the lazy dog. 0123456789";
    private string _customFontPath = "";
    private string _customMonoFontPath = "";

    public FontDemoViewModel()
    {
        DisplayName = "Fonts";
        _selectedFont = DarkraiseTheme.FontFamily;
        _selectedMonoFont = DarkraiseTheme.MonoFontFamily;
    }

    public List<FontFamily> SystemFonts { get; } = [.. Fonts.SystemFontFamilies.OrderBy(f => f.Source)];

    public FontFamily SelectedFont
    {
        get => _selectedFont;
        set
        {
            if (Set(ref _selectedFont, value) && value is not null)
            {
                DarkraiseTheme.FontFamily = value;
                CustomFontPath = "";
            }
        }
    }

    public FontFamily SelectedMonoFont
    {
        get => _selectedMonoFont;
        set
        {
            if (Set(ref _selectedMonoFont, value) && value is not null)
            {
                DarkraiseTheme.MonoFontFamily = value;
                CustomMonoFontPath = "";
            }
        }
    }

    public string PreviewText
    {
        get => _previewText;
        set => Set(ref _previewText, value);
    }

    public string CustomFontPath
    {
        get => _customFontPath;
        set => Set(ref _customFontPath, value);
    }

    public string CustomMonoFontPath
    {
        get => _customMonoFontPath;
        set => Set(ref _customMonoFontPath, value);
    }

    public ICommand BrowseFontCommand => new RelayCommand(BrowseFont);
    public ICommand BrowseMonoFontCommand => new RelayCommand(BrowseMonoFont);
    public ICommand ResetCommand => new RelayCommand(Reset);

    private void BrowseFont()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "Font files (*.ttf;*.otf)|*.ttf;*.otf",
            Title = "Select a font file",
        };
        if (dialog.ShowDialog() != true)
            return;

        DarkraiseTheme.SetFontFromFile(dialog.FileName);
        CustomFontPath = dialog.FileName;
        _selectedFont = DarkraiseTheme.FontFamily;
        NotifyOfPropertyChange(nameof(SelectedFont));
    }

    private void BrowseMonoFont()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "Font files (*.ttf;*.otf)|*.ttf;*.otf",
            Title = "Select a monospace font file",
        };
        if (dialog.ShowDialog() != true)
            return;

        DarkraiseTheme.SetMonoFontFromFile(dialog.FileName);
        CustomMonoFontPath = dialog.FileName;
        _selectedMonoFont = DarkraiseTheme.MonoFontFamily;
        NotifyOfPropertyChange(nameof(SelectedMonoFont));
    }

    private void Reset()
    {
        DarkraiseTheme.FontFamily = new FontFamily("Segoe UI Variable, Segoe UI, sans-serif");
        DarkraiseTheme.MonoFontFamily = new FontFamily("Cascadia Mono, Consolas, monospace");
        _selectedFont = DarkraiseTheme.FontFamily;
        _selectedMonoFont = DarkraiseTheme.MonoFontFamily;
        CustomFontPath = "";
        CustomMonoFontPath = "";
        NotifyOfPropertyChange(nameof(SelectedFont));
        NotifyOfPropertyChange(nameof(SelectedMonoFont));
    }
}
