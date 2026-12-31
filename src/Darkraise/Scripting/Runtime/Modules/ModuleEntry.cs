namespace Darkraise.Scripting.Runtime;

/// <summary>What is at an address: a module once its text is there and read, or the failure that every import of it gets.</summary>
internal sealed class ModuleEntry(string address, ModuleType type)
{
    public string Address { get; } = address;

    public ModuleType Type { get; } = type;

    public ModuleRecord? Record { get; set; }

    public ModuleFailure? Failure { get; set; }

    // The error object of a text that could not be read.
    public JsValue Thrown { get; set; }

    public bool IsSettled => Record is not null || Failure is not null;

    public List<ModuleGraphLoad>? Waiting { get; set; }
}
