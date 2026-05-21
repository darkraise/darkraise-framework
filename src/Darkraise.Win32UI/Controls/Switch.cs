namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Web-template-named alias for <see cref="ToggleSwitch"/>. The web's
/// <c>&lt;Switch&gt;</c> and Win32UI's existing <c>ToggleSwitch</c> render
/// the same UI affordance; this thin subclass exists so call sites
/// porting from the web don't have to rename the type. Use either; new
/// Win32UI code can keep using <see cref="ToggleSwitch"/> directly.
/// </summary>
public class Switch : ToggleSwitch
{
}
