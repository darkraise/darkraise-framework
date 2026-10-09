namespace Darkraise.Win32UI.AutomationApp.Script;

public class ScriptConstructorParam : IConstructorParam
{
    public string Name { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string? Value { get; set; }
    public bool IsRequired { get; set; }
    public bool IsEnum { get; set; }
    public Type? Type { get; set; }
    public List<KeyValuePair<string, string>> EnumSelection { get; set; } = [];
}
