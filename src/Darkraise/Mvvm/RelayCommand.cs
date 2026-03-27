using System.Windows.Input;

namespace Darkraise.Mvvm;

public class RelayCommand(Action execute, Func<bool>? canExecute = null) : ICommand
{
    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) => canExecute?.Invoke() ?? true;

    public void Execute(object? parameter) => execute();

    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

public class RelayCommand<T>(Action<T> execute, Func<T, bool>? canExecute = null) : ICommand
{
    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter)
    {
        if (parameter is T typed)
            return canExecute?.Invoke(typed) ?? true;
        if (parameter is null && !typeof(T).IsValueType)
            return canExecute?.Invoke(default!) ?? true;
        return false;
    }

    public void Execute(object? parameter)
    {
        if (parameter is T typed)
            execute(typed);
        else if (parameter is null && !typeof(T).IsValueType)
            execute(default!);
    }

    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
