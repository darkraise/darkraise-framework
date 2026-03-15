using System.Windows.Input;
using Darkraise.WpfEx;

namespace Darkraise.WpfDemo.ViewModels;

public class UtilitiesDemoViewModel : DarkraiseScreen
{
    private string _resultOutput = "";
    private string _paginationInfo = "";
    private int _currentPage = 1;
    private string _debounceInput = "";
    private string _debounceOutput = "";
    private string _taskControlOutput = "";
    private bool _isTaskRunning;
    private bool _isTaskPaused;
    private string _progressOutput = "";
    private double _progressValue;

    private InterruptionTokenSource? _interruptionSource;
    private readonly DebounceDispatcher _debouncer = new(500);

    public UtilitiesDemoViewModel()
    {
        DisplayName = "Utilities";
        UpdatePagination();
    }

    public string ResultOutput
    {
        get => _resultOutput;
        set => Set(ref _resultOutput, value);
    }

    public string PaginationInfo
    {
        get => _paginationInfo;
        set => Set(ref _paginationInfo, value);
    }

    public int CurrentPage
    {
        get => _currentPage;
        set
        {
            if (Set(ref _currentPage, value))
                UpdatePagination();
        }
    }

    public string DebounceInput
    {
        get => _debounceInput;
        set
        {
            if (Set(ref _debounceInput, value))
                OnDebounceInputChanged();
        }
    }

    public string DebounceOutput
    {
        get => _debounceOutput;
        set => Set(ref _debounceOutput, value);
    }

    public string TaskControlOutput
    {
        get => _taskControlOutput;
        set => Set(ref _taskControlOutput, value);
    }

    public bool IsTaskRunning
    {
        get => _isTaskRunning;
        set => Set(ref _isTaskRunning, value);
    }

    public bool IsTaskPaused
    {
        get => _isTaskPaused;
        set => Set(ref _isTaskPaused, value);
    }

    public string ProgressOutput
    {
        get => _progressOutput;
        set => Set(ref _progressOutput, value);
    }

    public double ProgressValue
    {
        get => _progressValue;
        set => Set(ref _progressValue, value);
    }

    public ICommand OperationSuccessCommand => new RelayCommand(ShowOperationSuccess);
    public ICommand OperationFailCommand => new RelayCommand(ShowOperationFail);
    public ICommand ActionSuccessCommand => new RelayCommand(ShowActionSuccess);
    public ICommand ActionFailCommand => new RelayCommand(ShowActionFail);
    public ICommand PrevPageCommand => new RelayCommand(() => CurrentPage > 1, () => CurrentPage--);
    public ICommand NextPageCommand => new RelayCommand(() => CurrentPage < 10, () => CurrentPage++);
    public ICommand StartTaskCommand => new RelayCommand(() => !IsTaskRunning, StartTask);
    public ICommand PauseTaskCommand => new RelayCommand(() => IsTaskRunning && !IsTaskPaused, PauseTask);
    public ICommand ResumeTaskCommand => new RelayCommand(() => IsTaskRunning && IsTaskPaused, ResumeTask);
    public ICommand CancelTaskCommand => new RelayCommand(() => IsTaskRunning, CancelTask);
    public ICommand RunProgressCommand => new RelayCommand(RunProgress);

    private void ShowOperationSuccess()
    {
        var result = OperationResult.Ok();
        var resultWithData = OperationResult.Ok(42);
        ResultOutput = $"OperationResult.Ok()\n" +
                       $"  Success: {result.Success}\n" +
                       $"  Message: {result.Message ?? "(null)"}\n\n" +
                       $"OperationResult.Ok(42)\n" +
                       $"  Success: {resultWithData.Success}\n" +
                       $"  Data: {resultWithData.Data}";
    }

    private void ShowOperationFail()
    {
        var result = OperationResult.Fail("Database connection timeout", 504);
        var resultWithData = OperationResult.Fail<string>("Not found", errorCode: 404);
        ResultOutput = $"OperationResult.Fail(\"Database connection timeout\", 504)\n" +
                       $"  Success: {result.Success}\n" +
                       $"  Message: {result.Message}\n" +
                       $"  ErrorCode: {result.ErrorCode}\n\n" +
                       $"OperationResult.Fail<string>(\"Not found\", 404)\n" +
                       $"  Success: {resultWithData.Success}\n" +
                       $"  Data: {resultWithData.Data ?? "(null)"}\n" +
                       $"  ErrorCode: {resultWithData.ErrorCode}";
    }

    private void ShowActionSuccess()
    {
        var result = ActionResult.Success();
        var resultWithData = ActionResult.Success("User created");
        ResultOutput = $"ActionResult.Success()\n" +
                       $"  IsSuccess: {result.IsSuccess}\n\n" +
                       $"ActionResult.Success(\"User created\")\n" +
                       $"  IsSuccess: {resultWithData.IsSuccess}\n" +
                       $"  Data: {resultWithData.Data}";
    }

    private void ShowActionFail()
    {
        var result = ActionResult.Failed("Validation error");
        var resultWithData = ActionResult.Failed("Access denied", data: "admin-only", message: "Requires admin role");
        ResultOutput = $"ActionResult.Failed(\"Validation error\")\n" +
                       $"  IsSuccess: {result.IsSuccess}\n" +
                       $"  Reason: {result.Reason}\n\n" +
                       $"ActionResult.Failed(\"Access denied\", ...)\n" +
                       $"  IsSuccess: {resultWithData.IsSuccess}\n" +
                       $"  Reason: {resultWithData.Reason}\n" +
                       $"  Data: {resultWithData.Data}\n" +
                       $"  Message: {resultWithData.Message}";
    }

    private void UpdatePagination()
    {
        var pagination = new PaginationData(TotalItems: 95, CurrentPage: CurrentPage, PageSize: 10);
        PaginationInfo = $"Total Items: {pagination.TotalItems}\n" +
                         $"Page Size: {pagination.PageSize}\n" +
                         $"Current Page: {pagination.CurrentPage}\n" +
                         $"Total Pages: {pagination.TotalPages}\n" +
                         $"Showing items {(pagination.CurrentPage - 1) * pagination.PageSize + 1}" +
                         $"-{Math.Min(pagination.CurrentPage * pagination.PageSize, pagination.TotalItems)}";
    }

    private void OnDebounceInputChanged()
    {
        _debouncer.Debounce(() =>
        {
            System.Windows.Application.Current.Dispatcher.Invoke(() =>
            {
                DebounceOutput = $"[{DateTime.Now:HH:mm:ss.fff}] Debounced value: \"{DebounceInput}\"";
            });
        });
    }

    private async void StartTask()
    {
        IsTaskRunning = true;
        IsTaskPaused = false;
        _interruptionSource?.Dispose();
        _interruptionSource = new InterruptionTokenSource();
        var token = _interruptionSource.Token;

        TaskControlOutput = "Task started...\n";

        try
        {
            for (int i = 1; i <= 20; i++)
            {
                token.ThrowIfCancellationRequested();
                await token.WaitForResumeAsync();

                await Task.Delay(300, token.CancellationToken);

                System.Windows.Application.Current.Dispatcher.Invoke(() =>
                {
                    TaskControlOutput += $"[{DateTime.Now:HH:mm:ss}] Step {i}/20" +
                                        (IsTaskPaused ? " (resumed)" : "") + "\n";
                });
            }

            System.Windows.Application.Current.Dispatcher.Invoke(() =>
                TaskControlOutput += "Task completed successfully!\n");
        }
        catch (OperationCanceledException)
        {
            System.Windows.Application.Current.Dispatcher.Invoke(() =>
                TaskControlOutput += "Task was cancelled.\n");
        }
        finally
        {
            System.Windows.Application.Current.Dispatcher.Invoke(() =>
            {
                IsTaskRunning = false;
                IsTaskPaused = false;
            });
        }
    }

    private async void PauseTask()
    {
        if (_interruptionSource != null)
        {
            await _interruptionSource.PauseAsync();
            IsTaskPaused = true;
            TaskControlOutput += $"[{DateTime.Now:HH:mm:ss}] Task paused.\n";
        }
    }

    private void ResumeTask()
    {
        if (_interruptionSource != null)
        {
            _interruptionSource.Resume();
            IsTaskPaused = false;
            TaskControlOutput += $"[{DateTime.Now:HH:mm:ss}] Task resumed.\n";
        }
    }

    private void CancelTask()
    {
        _interruptionSource?.Cancel();
    }

    private async void RunProgress()
    {
        ProgressValue = 0;
        ProgressOutput = "";

        var progress = new Progress<Reporter>(r =>
        {
            ProgressOutput += r + "\n";
            if (r.Status == ProgressStatus.Running)
                ProgressValue = r.Percentage * 100;
            else if (r.Status == ProgressStatus.Completed)
                ProgressValue = 100;
        });

        await Task.Run(async () =>
        {
            ((IProgress<Reporter>)progress).Report(Reporter.Start("DemoTask"));

            for (int i = 1; i <= 10; i++)
            {
                await Task.Delay(300);
                ((IProgress<Reporter>)progress).Report(Reporter.Running(i / 10.0, "DemoTask"));
            }

            ((IProgress<Reporter>)progress).Report(Reporter.Complete("DemoTask"));
        });
    }

    protected override async Task OnDeactivateAsync(bool close, CancellationToken cancellationToken)
    {
        if (close)
        {
            _interruptionSource?.Cancel();
            _interruptionSource?.Dispose();
        }

        await base.OnDeactivateAsync(close, cancellationToken);
    }
}
