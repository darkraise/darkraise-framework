using System.Linq;
using Darkraise.Text.IniBased.Core;

namespace Darkraise.Text.IniBased;

public class IniSection : IniCommentContainerBase
{
    public IniPropertyCollection Properties { get; set; }
    public string SectionName { get; set; }
    public string SectionValue { get; set; }

    public IniSection(string name, string value = null)
    {
        SectionName = name;
        SectionValue = value;
        Properties = new IniPropertyCollection() { Parent = this };
    }

    // public IniProperty this[string propertyName] => Properties[propertyName];
    public IniProperty Property(string key)
    {
        var property = Properties.FirstOrDefault(p => p.Key == key);
        if (property == null)
        {
            property = new IniProperty(key);
             Properties.Add(property);
        }

        return property;
    }

    public override string ToString()
    {
        return string.IsNullOrEmpty(SectionValue) ? $"[{SectionName}]" : $"[{SectionName} \"{SectionValue}\"]";
    }
}
