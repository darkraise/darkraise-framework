using Darkraise.Scripting.Compiling;

namespace Darkraise.Scripting.Runtime;

/// <summary>Where a module keeps an exported binding: a slot of its environment, read anew at each use.</summary>
internal readonly record struct ModuleCell(Environment Environment, int Slot)
{
    public ref JsValue Value => ref Environment.Slots[Slot];
}

/// <summary>The bindings of other modules that a module's code reads, by their place among its imports.</summary>
internal sealed class ModuleImports(ModuleCell[] cells) : HeapItem(Bytes + (long)cells.Length * CellBytes)
{
    private const int Bytes = 24 + Heap.HeaderBytes;
    private const int CellBytes = 16;

    public void Load(int index, FunctionTemplate t, int key, out JsValue result)
    {
        ref JsValue value = ref cells[index].Value;
        if (value.IsEmpty)
            throw Realm.DeadZone(t.Keys[key].Name);
        JsValue.Copy(value, out result);
    }

    internal override void Trace(HeapTracer tracer)
    {
        tracer.Add(Bytes + (long)cells.Length * CellBytes);
        foreach (ModuleCell cell in cells)
            tracer.Visit(cell.Environment);
    }
}
