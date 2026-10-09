namespace Darkraise.Win32UI.AutomationApp.Attributes;

[AttributeUsage(AttributeTargets.Class, Inherited = true)]
public class ScriptGroupAttribute(string groupName) : Attribute
{
    public string GroupName { get; } = groupName;
}
