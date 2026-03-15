using System.Text;
using System.Windows.Input;
using System.Windows.Threading;
using Darkraise.Automation.Os;
using Darkraise.WpfEx;

namespace Darkraise.WpfDemo.ViewModels;

public class SystemInfoDemoViewModel : DarkraiseScreen
{
    private string _computerInfo = "";
    private string _osVersionInfo = "";
    private string _uacInfo = "";
    private string _tickCountText = "";
    private bool _isTickCountRunning;
    private string _actionStatus = "";

    private DispatcherTimer? _tickTimer;

    public SystemInfoDemoViewModel()
    {
        DisplayName = "System Info";
    }

    // ========== Computer Info ==========

    public string ComputerInfo
    {
        get => _computerInfo;
        set => Set(ref _computerInfo, value);
    }

    public string TickCountText
    {
        get => _tickCountText;
        set => Set(ref _tickCountText, value);
    }

    public bool IsTickCountRunning
    {
        get => _isTickCountRunning;
        set => Set(ref _isTickCountRunning, value);
    }

    public ICommand RefreshComputerInfoCommand => new RelayCommand(RefreshComputerInfo);
    public ICommand ToggleTickCountCommand => new RelayCommand(ToggleTickCount);

    private void RefreshComputerInfo()
    {
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine($"User Name:       {Computer.UserName}");
            sb.AppendLine($"Machine Name:    {Computer.MachineName}");
            sb.AppendLine($"Processor Count: {Computer.ProcessorCount}");
            sb.AppendLine($"Is 64-bit OS:    {Computer.Is64BitOs}");
            sb.AppendLine($"Is On Battery:   {Computer.IsOnBattery}");
            sb.AppendLine($"Tick Count:      {Computer.TickCount:N0} ms");
            ComputerInfo = sb.ToString();
        }
        catch (Exception ex)
        {
            ComputerInfo = $"Error: {ex.Message}";
        }
    }

    private void ToggleTickCount()
    {
        if (_tickTimer != null)
        {
            _tickTimer.Stop();
            _tickTimer = null;
            IsTickCountRunning = false;
            TickCountText = "";
            return;
        }

        IsTickCountRunning = true;
        _tickTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _tickTimer.Tick += (_, _) =>
        {
            try
            {
                var ticks = Computer.TickCount;
                var uptime = TimeSpan.FromMilliseconds(ticks);
                TickCountText = $"{ticks:N0} ms ({uptime.Days}d {uptime.Hours}h {uptime.Minutes}m {uptime.Seconds}s)";
            }
            catch
            {
                TickCountText = "Error reading tick count";
            }
        };
        _tickTimer.Start();
    }

    // ========== OS Version ==========

    public string OsVersionInfo
    {
        get => _osVersionInfo;
        set => Set(ref _osVersionInfo, value);
    }

    public ICommand RefreshOsVersionCommand => new RelayCommand(RefreshOsVersion);

    private void RefreshOsVersion()
    {
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine($"Description:  {OsVersion.Description}");
            sb.AppendLine($"Version:      {OsVersion.Major}.{OsVersion.Minor}.{OsVersion.Build}");
            sb.AppendLine($"Is Windows:   {OsVersion.IsWindows}");
            sb.AppendLine($"Is ARM64 OS:  {OsVersion.IsArm64OS}");
            sb.AppendLine($"ARM64 Proc:   {OsVersion.IsArm64Process}");
            sb.AppendLine();
            sb.AppendLine("Minimum Version Checks:");
            sb.AppendLine($"  Win 10:        {OsVersion.MinWin10}");
            sb.AppendLine($"  Win 10 1607:   {OsVersion.MinWin10_1607}");
            sb.AppendLine($"  Win 10 1809:   {OsVersion.MinWin10_1809}");
            sb.AppendLine($"  Win 10 1903:   {OsVersion.MinWin10_1903}");
            sb.AppendLine($"  Win 11:        {OsVersion.MinWin11}");
            sb.AppendLine($"  Win 11 22H2:   {OsVersion.MinWin11_22H2}");
            sb.AppendLine($"  Win 11 23H2:   {OsVersion.MinWin11_23H2}");
            sb.AppendLine($"  Win 11 24H2:   {OsVersion.MinWin11_24H2}");
            OsVersionInfo = sb.ToString();
        }
        catch (Exception ex)
        {
            OsVersionInfo = $"Error: {ex.Message}";
        }
    }

    // ========== UAC & Elevation ==========

    public string UacInfoText
    {
        get => _uacInfo;
        set => Set(ref _uacInfo, value);
    }

    public ICommand RefreshUacInfoCommand => new RelayCommand(RefreshUacInfo);

    private void RefreshUacInfo()
    {
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine($"Is Admin:         {UacInfo.IsAdmin}");
            sb.AppendLine($"Is Elevated:      {UacInfo.IsElevated}");
            sb.AppendLine($"Integrity Level:  {UacInfo.IntegrityLevel}");
            sb.AppendLine($"UAC Enabled:      {UacInfo.IsUacEnabled}");
            sb.AppendLine($"UI Access:        {UacInfo.IsUIAccess}");
            UacInfoText = sb.ToString();
        }
        catch (Exception ex)
        {
            UacInfoText = $"Error: {ex.Message}";
        }
    }

    // ========== Computer Actions ==========

    public string ActionStatus
    {
        get => _actionStatus;
        set => Set(ref _actionStatus, value);
    }

    public ICommand ScreenOffCommand => new RelayCommand(DoScreenOff);
    public ICommand ScreenOnCommand => new RelayCommand(DoScreenOn);
    public ICommand LockCommand => new RelayCommand(DoLock);

    private void DoScreenOff()
    {
        var result = System.Windows.MessageBox.Show(
            "This will turn off your monitor. Continue?",
            "Screen Off",
            System.Windows.MessageBoxButton.YesNo,
            System.Windows.MessageBoxImage.Warning);

        if (result != System.Windows.MessageBoxResult.Yes) return;

        try
        {
            Computer.ScreenOff();
            ActionStatus = $"[{DateTime.Now:HH:mm:ss}] Screen turned off.";
        }
        catch (Exception ex)
        {
            ActionStatus = $"Error: {ex.Message}";
        }
    }

    private void DoScreenOn()
    {
        try
        {
            Computer.ScreenOn();
            ActionStatus = $"[{DateTime.Now:HH:mm:ss}] Screen turned on.";
        }
        catch (Exception ex)
        {
            ActionStatus = $"Error: {ex.Message}";
        }
    }

    private void DoLock()
    {
        var result = System.Windows.MessageBox.Show(
            "This will lock your workstation. Continue?",
            "Lock Workstation",
            System.Windows.MessageBoxButton.YesNo,
            System.Windows.MessageBoxImage.Warning);

        if (result != System.Windows.MessageBoxResult.Yes) return;

        try
        {
            Computer.Lock();
            ActionStatus = $"[{DateTime.Now:HH:mm:ss}] Workstation locked.";
        }
        catch (Exception ex)
        {
            ActionStatus = $"Error: {ex.Message}";
        }
    }

    // ========== Lifecycle ==========

    protected override async Task OnDeactivateAsync(bool close, CancellationToken cancellationToken)
    {
        if (close)
        {
            _tickTimer?.Stop();
            _tickTimer = null;
        }

        await base.OnDeactivateAsync(close, cancellationToken);
    }
}
