namespace Darkraise.Win32UI.AutomationApp.Logging;

public class ScriptFileSinkOptions
{
    public string DirectoryPath { get; set; } = @"{AppDirectory}\Logs\{ScriptName}";
    public string DebugFilenamePattern { get; set; } = "DEBUG-{Timestamp:yyyy_MM_dd_HHmmss}.script.log";
    public string ErrorFilenamePattern { get; set; } = "ERROR-{Timestamp:yyyy_MM_dd_HHmmss}.script.log";
    public long FileSizeLimitBytes { get; set; } = 10 * 1024 * 1024;
    public int RetainedFileCountLimit { get; set; } = 5;
}
