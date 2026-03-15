namespace Darkraise.AutomationApp.Attributes;

[AttributeUsage(AttributeTargets.Class, Inherited = true)]
public class ScriptGroupAttribute(string groupName) : Attribute
{
    public string GroupName { get; } = groupName;
}
