using System.Windows.Input;

namespace Darkraise.WpfEx;

/// <summary>
/// An <see cref="ICommand"/> whose handler is asynchronous.
/// <para>
/// Passing an async lambda to <see cref="RelayCommand"/> compiles it to <c>async void</c>: the
/// command returns as soon as the handler hits its first await, and any exception after that
/// point is raised on the synchronization context where nothing can catch it. This command keeps
/// the returned task, blocks re-entry while it runs, and routes faults to a handler.
/// </para>
/// </summary>
public sealed class AsyncRelayCommand : ICommand
{
    private readonly Func<Task> _execute;
    private readonly Func<bool>? _canExecute;
    private readonly Action<Exception>? _onError;
    private bool _isRunning;

    /// <summary>
    /// Creates a new asynchronous command.
    /// </summary>
    /// <param name="execute">The asynchronous handler.</param>
    /// <param name="canExecute">Optional guard evaluated alongside the running state.</param>
    /// <param name="onError">Optional fault handler; without one, faults go to <see cref="System.Diagnostics.Trace"/>.</param>
    public AsyncRelayCommand(Func<Task> execute, Func<bool>? canExecute = null, Action<Exception>? onError = null)
    {
        ArgumentNullException.ThrowIfNull(execute);
        _execute = execute;
        _canExecute = canExecute;
        _onError = onError;
    }

    /// <inheritdoc />
    public event EventHandler? CanExecuteChanged;

    /// <inheritdoc />
    public bool CanExecute(object? parameter) => !_isRunning && (_canExecute is null || _canExecute());

    /// <inheritdoc />
    public async void Execute(object? parameter)
    {
        // async void is unavoidable on ICommand.Execute; what matters is that nothing escapes it.
        if (!CanExecute(parameter))
            return;

        _isRunning = true;
        RaiseCanExecuteChanged();

        try
        {
            await _execute();
        }
        catch (Exception ex)
        {
            if (_onError is not null)
                _onError(ex);
            else
                System.Diagnostics.Trace.TraceError($"Async command failed: {ex}");
        }
        finally
        {
            _isRunning = false;
            RaiseCanExecuteChanged();
        }
    }

    /// <summary>
    /// Re-evaluates <see cref="CanExecute"/> for bound controls.
    /// </summary>
    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
