namespace Darkraise.Win32UI.AutomationApp.Images;

public class ImageDefinition
{
    public string Image { get; set; } = string.Empty;
    public int Diff { get; set; } = 30;

    public override string ToString() => $"{Image}, Diff: {Diff}";
}
