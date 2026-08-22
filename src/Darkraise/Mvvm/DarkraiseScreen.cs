using System.Runtime.CompilerServices;
using Darkraise.Dialogs;
using Darkraise.Logging;

namespace Darkraise.Mvvm;

/// <summary>
/// Base screen ViewModel with lifecycle, DI integration, and common functionality.
/// </summary>
public abstract class DarkraiseScreen : DarkraisePropertyChangedBase, IScreen
{
    private static IApplicationContext? _appContext;

    private readonly Dictionary<string, DebounceDispatcher> _debounceDispatchers = [];
    private bool _isBusy;
    private bool _isInitialized;
    private bool _isActive;
    private bool _isActivating;
    private string _displayName = string.Empty;
    private ISimpleLogger? _logger;

    /// <summary>
    /// Sets the application context used for service resolution and UI thread marshaling.
    /// Must be called during application startup before any screen is activated.
    /// </summary>
    public static void SetApplicationContext(IApplicationContext context) => _appContext = context;

    /// <summary>
    /// Gets or sets the display name for this screen.
    /// </summary>
    public string DisplayName
    {
        get => _displayName;
        set => Set(ref _displayName, value);
    }

    /// <summary>
    /// Gets whether this screen has been initialized.
    /// </summary>
    public bool IsInitialized
    {
        get => _isInitialized;
        private set => Set(ref _isInitialized, value);
    }

    /// <summary>
    /// Gets whether this screen is currently active.
    /// </summary>
    public bool IsActive
    {
        get => _isActive;
        private set => Set(ref _isActive, value);
    }

    /// <summary>
    /// Gets or sets whether the ViewModel is busy with an operation.
    /// </summary>
    public bool IsBusy
    {
        get => _isBusy;
        set => Set(ref _isBusy, value);
    }

    /// <summary>
    /// Action invoked by <see cref="TryCloseAsync"/> to close the hosting window.
    /// Set by the UI framework's window manager when creating the window.
    /// </summary>
    public Action<bool?>? CloseAction { get; set; }

    /// <summary>
    /// Activates this screen. Called by conductors or infrastructure.
    /// </summary>
    public async Task ActivateAsync(CancellationToken cancellationToken = default)
    {
        if (IsActive || _isActivating)
            return;

        _isActivating = true;
        try
        {
            if (!IsInitialized)
            {
                await OnInitializedAsync(cancellationToken);
                IsInitialized = true;
            }

            IsActive = true;
            await OnActivatedAsync(cancellationToken);
        }
        finally
        {
            _isActivating = false;
        }
    }

    /// <summary>
    /// Deactivates this screen. Called by conductors or infrastructure.
    /// </summary>
    public async Task DeactivateAsync(bool close, CancellationToken cancellationToken = default)
    {
        if (!IsActive && !close)
            return;

        IsActive = false;
        await OnDeactivatedAsync(close, cancellationToken);
    }

    /// <summary>
    /// Requests closing this screen. Invokes <see cref="CloseAction"/> if set.
    /// </summary>
    public Task TryCloseAsync(bool? dialogResult = null)
    {
        CloseAction?.Invoke(dialogResult);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Called once when the screen is first activated. Override to load data.
    /// </summary>
    protected virtual Task OnInitializedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Called each time the screen is activated.
    /// </summary>
    protected virtual Task OnActivatedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Called each time the screen is deactivated.
    /// </summary>
    /// <param name="close">True if the screen is being closed permanently.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    protected virtual Task OnDeactivatedAsync(bool close, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Compatibility alias for <see cref="DarkraisePropertyChangedBase.OnPropertyChanged"/>.
    /// </summary>
    protected void NotifyOfPropertyChange([CallerMemberName] string? propertyName = null) => OnPropertyChanged(propertyName);

    /// <summary>
    /// Resolves a service from the application's DI container.
    /// </summary>
    protected static T Resolve<T>()
        where T : class =>
        _appContext?.Resolve<T>()
        ?? throw new InvalidOperationException(
            "ApplicationContext not set. Call DarkraiseScreen.SetApplicationContext() during app startup."
        );

    /// <summary>
    /// Gets a logger for this ViewModel type.
    /// </summary>
    protected ISimpleLogger Logger => _logger ??= Resolve<ISimpleLoggerFactory>().CreateLogger(GetType().Name);

    /// <summary>
    /// Gets the dialog service for showing dialogs.
    /// </summary>
    protected IDialogService Dialog => Resolve<IDialogService>();

    /// <summary>
    /// Sets a property with debounced notification.
    /// </summary>
    protected void DebouncedSet<T>(ref T field, T value, string propertyName, int delay = 500)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return;
        }

        if (!_debounceDispatchers.TryGetValue(propertyName, out var dispatcher))
        {
            dispatcher = new DebounceDispatcher(delay);
            _debounceDispatchers[propertyName] = dispatcher;
        }

        field = value;
        dispatcher.Debounce(() =>
        {
            if (_appContext?.Dispatcher is { } disp && !disp.CheckAccess())
                disp.Invoke(() => OnPropertyChanged(propertyName));
            else
                OnPropertyChanged(propertyName);
        });
    }

    /// <summary>
    /// Sets a property and executes a callback if the value changed.
    /// </summary>
    protected bool Set<T>(ref T field, T value, string propertyName, Action callback)
    {
        if (Set(ref field, value, propertyName))
        {
            callback();
            return true;
        }
        return false;
    }

    /// <summary>
    /// Sets a property and notifies multiple property names.
    /// </summary>
    protected bool SetAndNotify<T>(ref T field, T value, params string[] propertyNames)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        foreach (var propertyName in propertyNames)
        {
            OnPropertyChanged(propertyName);
        }
        return true;
    }

    private void SetIsBusyOnUIThread(bool value)
    {
        if (_appContext?.Dispatcher is { } disp && !disp.CheckAccess())
            disp.Invoke(() => IsBusy = value);
        else
            IsBusy = value;
    }

    /// <summary>
    /// Runs a task while showing the busy indicator. Faults are logged; cancellation
    /// propagates to the caller instead of being reported as an error.
    /// </summary>
    protected async Task RunBlockUITask(Task task)
    {
        IsBusy = true;
        try
        {
            await task;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logger.Error("Error in RunBlockUITask", ex);
        }
        finally
        {
            SetIsBusyOnUIThread(false);
        }
    }

    /// <summary>
    /// Runs an action while showing the busy indicator. Faults are logged; cancellation
    /// propagates to the caller instead of being reported as an error.
    /// </summary>
    protected async Task RunBlockUITask(Action action)
    {
        IsBusy = true;
        try
        {
            await Task.Run(action);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logger.Error("Error in RunBlockUITask", ex);
        }
        finally
        {
            SetIsBusyOnUIThread(false);
        }
    }

    /// <summary>
    /// Runs a task factory while showing the busy indicator. Faults are logged; cancellation
    /// propagates to the caller instead of being reported as an error.
    /// </summary>
    protected async Task RunBlockUITask(Func<Task> task)
    {
        IsBusy = true;
        try
        {
            await task();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logger.Error("Error in RunBlockUITask", ex);
        }
        finally
        {
            SetIsBusyOnUIThread(false);
        }
    }

    /// <summary>
    /// Runs a task with result while showing the busy indicator. Faults are logged;
    /// cancellation propagates to the caller instead of being reported as an error.
    /// </summary>
    protected async Task<T?> RunBlockUITask<T>(Task<T> task)
    {
        IsBusy = true;
        try
        {
            return await task;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logger.Error("Error in RunBlockUITask", ex);
            return default;
        }
        finally
        {
            SetIsBusyOnUIThread(false);
        }
    }

    /// <summary>
    /// Runs a task factory with result while showing the busy indicator. Faults are logged;
    /// cancellation propagates to the caller instead of being reported as an error.
    /// </summary>
    protected async Task<T?> RunBlockUITask<T>(Func<Task<T>> task)
    {
        IsBusy = true;
        try
        {
            return await task();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logger.Error("Error in RunBlockUITask", ex);
            return default;
        }
        finally
        {
            SetIsBusyOnUIThread(false);
        }
    }
}
