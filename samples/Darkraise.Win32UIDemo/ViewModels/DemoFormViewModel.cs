using Darkraise.Mvvm;
using Darkraise.Mvvm.Attributes;

namespace Darkraise.Win32UIDemo.ViewModels;

[TransientViewModel]
public sealed class DemoFormViewModel : DarkraiseScreen
{
    private const string InitialGreeting = "Fill in a name, then press Greet.";

    private string _name = string.Empty;
    private bool _shout;
    private string _greeting = InitialGreeting;
    private int _greetCount;

    public DemoFormViewModel()
    {
        GreetCommand = new RelayCommand(Greet, () => CanGreet);
        ResetCommand = new RelayCommand(Reset);
    }

    public RelayCommand GreetCommand { get; }

    public RelayCommand ResetCommand { get; }

    public string Name
    {
        get => _name;
        set
        {
            if (Set(ref _name, value))
            {
                OnPropertyChanged(nameof(CanGreet));
                GreetCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool Shout
    {
        get => _shout;
        set => Set(ref _shout, value);
    }

    public string Greeting
    {
        get => _greeting;
        private set => Set(ref _greeting, value);
    }

    public bool CanGreet => !string.IsNullOrWhiteSpace(Name);

    protected override Task OnInitializedAsync(CancellationToken cancellationToken)
    {
        Name = "Ada Lovelace";
        return Task.CompletedTask;
    }

    private void Greet()
    {
        _greetCount++;
        var text = $"Hello, {Name.Trim()}! Greeted {_greetCount} time{(_greetCount == 1 ? "" : "s")} so far.";
        Greeting = Shout ? text.ToUpperInvariant() : text;
    }

    private void Reset()
    {
        Name = string.Empty;
        Shout = false;
        _greetCount = 0;
        Greeting = InitialGreeting;
    }
}
