namespace Darkraise.Scripting.Runtime;

/// <summary>What <c>import * as name</c> names: the exports of a module, sorted, which read its bindings as they are.</summary>
internal sealed class ModuleNamespace : JsObject
{
    private const int ExportBytes = 48;

    private readonly Dictionary<string, ModuleCell> _exports;
    private readonly List<string> _names;

    public ModuleNamespace(Realm realm, List<string> sortedNames, Dictionary<string, ModuleCell> exports)
        : base(null)
    {
        Heap.Allocate((long)exports.Count * ExportBytes);
        _names = sortedNames;
        _exports = exports;
        Add(realm.SymbolToStringTag, "Module", PropertyFlags.None);
        Extensible = false;
    }

    public override string Class => "Module";

    // Whether it has the property, also an export that has no value yet.
    public bool Has(in PropertyKey key) => key.IsSymbol ? base.TryGetOwnProperty(key, out _) : _exports.ContainsKey(key.Name);

    public override bool TryGetOwnProperty(in PropertyKey key, out PropertyDescriptor descriptor)
    {
        if (key.IsSymbol)
            return base.TryGetOwnProperty(key, out descriptor);
        descriptor = default;
        if (!_exports.TryGetValue(key.Name, out ModuleCell cell))
            return false;
        JsValue value = cell.Value;
        if (value.IsEmpty)
            throw Realm.DeadZone(key.Name);
        descriptor = new PropertyDescriptor { Flags = PropertyFlags.Writable | PropertyFlags.Enumerable, Value = value };
        return true;
    }

    // Accepts only what the property is already.
    public override bool DefineOwnProperty(in PropertyKey key, in PropertyDescriptor descriptor)
    {
        if (key.IsSymbol)
            return base.DefineOwnProperty(key, descriptor);
        if (!TryGetOwnProperty(key, out PropertyDescriptor current))
            return false;
        DescriptorFields fields = descriptor.Fields;
        return (fields & (DescriptorFields.Get | DescriptorFields.Set)) == 0
            && ((fields & DescriptorFields.Configurable) == 0 || !descriptor.Configurable)
            && ((fields & DescriptorFields.Enumerable) == 0 || descriptor.Enumerable)
            && ((fields & DescriptorFields.Writable) == 0 || descriptor.Writable)
            && ((fields & DescriptorFields.Value) == 0 || Operations.SameValue(descriptor.Value, current.Value));
    }

    public override bool Delete(in PropertyKey key) => key.IsSymbol ? base.Delete(key) : !_exports.ContainsKey(key.Name);

    public override void CollectOwnKeys(List<PropertyKey> keys)
    {
        Heap.Step(_names.Count);
        foreach (string name in _names)
            keys.Add(name);
        base.CollectOwnKeys(keys);
    }

    // Sealed from the start; an export can always change, so it is never frozen.
    public override void Restrict(bool freeze)
    {
        if (!freeze)
            return;
        foreach (string name in _names)
        {
            TryGetOwnProperty(name, out _);
            throw JsException.Type($"Cannot redefine property: {name}");
        }
    }

    public override bool IsRestricted(bool frozen) => !frozen || _names.Count == 0;

    public override bool MayHaveIndices => true;

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Add((long)_exports.Count * ExportBytes);
        foreach (ModuleCell cell in _exports.Values)
            tracer.Visit(cell.Environment);
    }
}
