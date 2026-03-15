using System.Windows.Input;
using Darkraise.WpfEx;

namespace Darkraise.WpfDemo.ViewModels;

public class ControlsDemoViewModel : DarkraiseScreen
{
    private string _textBoxValue = "Hello World";
    private int _numericValue = 42;
    private bool _isChecked = true;
    private bool _toggleValue;
    private int _sliderValue = 50;
    private string _selectedItem = "Option 1";
    private DateTime _selectedDate = DateTime.Today;

    public ControlsDemoViewModel()
    {
        DisplayName = "Controls";
    }

    public string TextBoxValue
    {
        get => _textBoxValue;
        set => Set(ref _textBoxValue, value);
    }

    public int NumericValue
    {
        get => _numericValue;
        set => Set(ref _numericValue, value);
    }

    public bool IsChecked
    {
        get => _isChecked;
        set => Set(ref _isChecked, value);
    }

    public bool ToggleValue
    {
        get => _toggleValue;
        set => Set(ref _toggleValue, value);
    }

    public int SliderValue
    {
        get => _sliderValue;
        set => Set(ref _sliderValue, value);
    }

    public string SelectedItem
    {
        get => _selectedItem;
        set => Set(ref _selectedItem, value);
    }

    public DateTime SelectedDate
    {
        get => _selectedDate;
        set => Set(ref _selectedDate, value);
    }

    public List<string> ComboBoxItems { get; } =
    [
        "Option 1",
        "Option 2",
        "Option 3",
        "Option 4"
    ];

    public ICommand ResetCommand => new RelayCommand(Reset);

    private void Reset()
    {
        TextBoxValue = "Hello World";
        NumericValue = 42;
        IsChecked = true;
        ToggleValue = false;
        SliderValue = 50;
        SelectedItem = "Option 1";
        SelectedDate = DateTime.Today;
    }
}
