using System.Diagnostics.CodeAnalysis;
using Darkraise.Win32UI.Automation;
using Darkraise.Win32UI.AutomationApp.Extensions;

namespace Darkraise.Win32UI.AutomationApp.Script;

public class ScriptDefinition
{
    public string Group { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;

    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)]
    public Type ScriptType { get; set; } = null!;
    public List<ScriptConstructorParam> DefaultConstructorParams { get; set; } = [];

    public IScript? CreateScript()
    {
        if (DefaultConstructorParams.Any(x => x.IsRequired))
        {
            throw new AutomationException("Cannot create script without required constructor params");
        }

        return (IScript?)Activator.CreateInstance(ScriptType, [.. DefaultConstructorParams.Select(x => x.Value)]);
    }

    public IScript? CreateScript(IEnumerable<IConstructorParam> constructorParams)
    {
        if (DefaultConstructorParams.Count == 0)
        {
            return CreateScript();
        }

        return (IScript?)Activator.CreateInstance(ScriptType, [.. constructorParams.Select(x => x.ToParamValue())]);
    }
}
