namespace Darkraise.Text.Structured.Models;

public class Property<T>
{
    public string? Key { get; set; }
    public T? Value { get; set; }
}

public class Property : Property<string> { }
