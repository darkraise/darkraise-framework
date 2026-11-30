namespace Darkraise.Testing.Generators.Model;

internal enum ReturnKind
{
    Void,
    Task,
    ValueTask,
}

// Name is escaped with @ when it is a keyword; Timeout is in milliseconds, 0 or less declaring none.
internal sealed record TestMethodModel(
    string Name,
    string Id,
    bool IsStatic,
    ReturnKind Return,
    string DisplayName,
    string? Skip,
    int Timeout
);
