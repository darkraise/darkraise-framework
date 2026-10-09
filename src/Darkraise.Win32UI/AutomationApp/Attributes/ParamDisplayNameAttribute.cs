namespace Darkraise.Win32UI.AutomationApp.Attributes;

[AttributeUsage(AttributeTargets.Parameter)]
public class ParamDisplayNameAttribute(string displayName) : Attribute
{
    public string DisplayName { get; } = displayName;
}
