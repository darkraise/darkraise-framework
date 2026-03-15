namespace Darkraise.AutomationApp;

public interface IConstructorParam
{
    string Name { get; }
    string? Value { get; }
    Type? Type { get; }
}
