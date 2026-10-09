namespace Darkraise.Win32UI.AutomationApp.Script;

public class ScriptOptions
{
    public LoopType LoopType { get; set; } = LoopType.Count;
    public int LoopCount { get; set; } = 1;
    public int LoopInterval { get; set; } = 0;
    public int LoopDuration { get; set; } = 0;
    public bool ShowControlOnly { get; set; }
    public string Hotkey { get; set; } = string.Empty;
    public bool NotifyOnFinish { get; set; }
    public bool ShowDefaultStatusMessage { get; set; }
    public bool LogStatusToFile { get; set; }
    public string ImagePostFix { get; set; } = string.Empty;
}
