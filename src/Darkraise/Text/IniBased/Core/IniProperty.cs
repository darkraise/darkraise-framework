using Darkraise.Text.IniBased.Core;

namespace Darkraise.Text.IniBased;

public class IniProperty(string key, string value = null) : IniCommentContainerBase
{
    public string Key { get; set; } = key;
    public string Value { get; set; } = value;
    public IniSection Parent { get; set; }

    public override string ToString()
    {
        return $"{Key}={Value}";
    }
}
