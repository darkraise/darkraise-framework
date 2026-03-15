using System.Collections.ObjectModel;
using System.Windows.Input;
using Darkraise.WpfEx;

namespace Darkraise.WpfDemo.ViewModels;

public class CommandsDemoViewModel : DarkraiseScreen
{
    private int _clickCount;
    private string _statusMessage = "Ready";

    public CommandsDemoViewModel()
    {
        DisplayName = "Commands";
        LogMessages = [];
    }

    public int ClickCount
    {
        get => _clickCount;
        set => Set(ref _clickCount, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        set => Set(ref _statusMessage, value);
    }

    public ObservableCollection<string> LogMessages { get; }

    public ICommand IncrementCommand => new RelayCommand(Increment);
    public ICommand DecrementCommand => new RelayCommand(() => ClickCount > 0, Decrement);
    public ICommand ResetCommand => new RelayCommand(ResetCounter);
    public ICommand LongRunningCommand => new RelayCommand(ExecuteLongRunningTask);
    public ICommand ClearLogCommand => new RelayCommand(() => LogMessages.Count > 0, ClearLog);

    private void Increment()
    {
        ClickCount++;
        AddLog($"Incremented to {ClickCount}");
        StatusMessage = $"Count: {ClickCount}";
    }

    private void Decrement()
    {
        ClickCount--;
        AddLog($"Decremented to {ClickCount}");
        StatusMessage = $"Count: {ClickCount}";
    }

    private void ResetCounter()
    {
        ClickCount = 0;
        AddLog("Counter reset");
        StatusMessage = "Counter reset to 0";
    }

    private async void ExecuteLongRunningTask()
    {
        AddLog("Starting long-running task...");
        StatusMessage = "Working...";

        await RunBlockUITask(async () =>
        {
            for (var i = 1; i <= 5; i++)
            {
                await Task.Delay(500);
                System.Windows.Application.Current.Dispatcher.Invoke(() =>
                    AddLog($"Progress: {i * 20}%"));
            }
        });

        StatusMessage = "Task completed!";
        AddLog("Long-running task completed");
    }

    private void ClearLog()
    {
        LogMessages.Clear();
        AddLog("Log cleared");
    }

    private void AddLog(string message)
    {
        LogMessages.Insert(0, $"[{DateTime.Now:HH:mm:ss}] {message}");
    }
}
