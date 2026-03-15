using System.Windows.Input;

namespace Darkraise.WpfEx;

/// <summary>
/// A generic relay command implementation for WPF MVVM patterns.
/// </summary>
/// <typeparam name="T">The command parameter type.</typeparam>
public class RelayCommand<T> : ICommand
{
    private readonly Predicate<T?>? _canExecute;
    private readonly Action<T?> _execute;

    /// <summary>
    /// Creates a new RelayCommand with the specified execute action.
    /// </summary>
    /// <param name="execute">The action to execute.</param>
    public RelayCommand(Action<T?> execute)
        : this(null, execute)
    {
    }

    /// <summary>
    /// Creates a new RelayCommand with the specified can-execute predicate and execute action.
    /// </summary>
    /// <param name="canExecute">The predicate to determine if the command can execute.</param>
    /// <param name="execute">The action to execute.</param>
    public RelayCommand(Predicate<T?>? canExecute, Action<T?> execute)
    {
        ArgumentNullException.ThrowIfNull(execute);
        _canExecute = canExecute;
        _execute = execute;
    }

    /// <inheritdoc />
    public bool CanExecute(object? parameter)
    {
        return _canExecute == null || _canExecute((T?)parameter);
    }

    /// <inheritdoc />
    public void Execute(object? parameter)
    {
        _execute((T?)parameter);
    }

    /// <inheritdoc />
    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }
}

/// <summary>
/// A non-generic relay command implementation for WPF MVVM patterns.
/// </summary>
public class RelayCommand : ICommand
{
    private readonly Func<bool>? _canExecute;
    private readonly Action _execute;

    /// <summary>
    /// Creates a new RelayCommand with the specified execute action.
    /// </summary>
    /// <param name="execute">The action to execute.</param>
    public RelayCommand(Action execute)
        : this(null, execute)
    {
    }

    /// <summary>
    /// Creates a new RelayCommand with the specified can-execute function and execute action.
    /// </summary>
    /// <param name="canExecute">The function to determine if the command can execute.</param>
    /// <param name="execute">The action to execute.</param>
    public RelayCommand(Func<bool>? canExecute, Action execute)
    {
        ArgumentNullException.ThrowIfNull(execute);
        _canExecute = canExecute;
        _execute = execute;
    }

    /// <inheritdoc />
    public bool CanExecute(object? parameter)
    {
        return _canExecute == null || _canExecute();
    }

    /// <inheritdoc />
    public void Execute(object? parameter)
    {
        _execute();
    }

    /// <inheritdoc />
    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }
}
