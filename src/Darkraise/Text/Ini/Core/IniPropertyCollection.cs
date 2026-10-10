using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace Darkraise.Text.Ini;

public class IniPropertyCollection : IEnumerable<IniProperty>
{
    internal IniSection? Parent { get; set; }
    private readonly Dictionary<string, IniProperty> InnerDict;

    public IniPropertyCollection()
    {
        InnerDict = [];
    }

    public IniPropertyCollection(IEnumerable<IniProperty> collection)
    {
        InnerDict = collection.ToDictionary(ip => ip.Key);
    }

    public string? this[string key]
    {
        get => InnerDict.TryGetValue(key, out var result) ? result.Value : null;
        set => Set(key, value, out _);
    }

    public bool Add(IniProperty property)
    {
        if (InnerDict.TryAdd(property.Key, property))
        {
            property.Parent = Parent;
            return true;
        }
        return false;
    }

    public void Set(string key, string? value, out IniProperty property)
    {
        if (!InnerDict.TryGetValue(key, out var existing))
        {
            property = new IniProperty(key, value) { Parent = Parent };
            InnerDict.Add(key, property);
        }
        else
        {
            property = existing;
            property.Value = value;
        }
    }

    public void MergeFrom(IniPropertyCollection collection, bool overrideDuplicated = false)
    {
        ArgumentNullException.ThrowIfNull(collection);

        foreach (var item in collection)
        {
            if (InnerDict.TryGetValue(item.Key, out var property) && overrideDuplicated)
            {
                property.Value = item.Value;
                continue;
            }
            InnerDict.Add(item.Key, item);
        }
    }

    public void MergeInto(IniPropertyCollection target, bool overrideDuplicated = false)
    {
        ArgumentNullException.ThrowIfNull(target);

        foreach (var item in InnerDict)
        {
            if (target[item.Key] != null && overrideDuplicated)
            {
                target[item.Key] = item.Value.Value;
                continue;
            }
            target.Add(item.Value);
        }
    }

    public void ForEach(Action<IniProperty> action)
    {
        foreach (var p in InnerDict.Values)
        {
            action?.Invoke(p);
        }
    }

    public IEnumerator<IniProperty> GetEnumerator()
    {
        return InnerDict.Values.GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return InnerDict.Values.GetEnumerator();
    }
}
