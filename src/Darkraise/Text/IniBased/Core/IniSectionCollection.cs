using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace Darkraise.Text.IniBased;

public class IniSectionCollection : IEnumerable<IniSection>, ICollection<IniSection>
{
    private readonly Dictionary<string, IniSection> InnerDict;

    public IniSectionCollection()
    {
        InnerDict = [];
    }

    public IniSectionCollection(IEnumerable<IniSection> collection)
    {
        InnerDict = collection.ToDictionary(s => s.SectionName);
    }

    public IniPropertyCollection this[string sectionName, string sectionValue = null] =>
        InnerDict.TryGetValue(PopulateKey(sectionName, sectionValue), out var section) ? section.Properties : null;

    public int Count => InnerDict.Count;

    public bool IsReadOnly => false;

    public void Add(IniSection item)
    {
        if (item == null)
        {
            return;
        }

        var key = PopulateKey(item);
        if (item == null || InnerDict.ContainsKey(key))
        {
            return;
        }

        InnerDict.Add(key, item);
    }

    public void Clear()
    {
        InnerDict.Clear();
    }

    public bool Contains(IniSection item)
    {
        return InnerDict.ContainsValue(item);
    }

    public void CopyTo(IniSection[] array, int arrayIndex)
    {
        InnerDict.Values.CopyTo(array, arrayIndex);
    }

    public IEnumerator<IniSection> GetEnumerator()
    {
        return InnerDict.Values.GetEnumerator();
    }

    public bool Remove(IniSection item)
    {
        return InnerDict.Remove(PopulateKey(item));
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return InnerDict.Values.GetEnumerator();
    }

    private static string PopulateKey(string name, string value)
    {
        return string.IsNullOrEmpty(value) ? name : $"{name}_{value}";
    }

    private static string PopulateKey(IniSection item)
    {
        return PopulateKey(item.SectionName, item.SectionValue);
    }
}
