using Darkraise.Imaging;

namespace Darkraise.Imaging.Documents;

public readonly record struct OperationProgress(double? Fraction, string Phase);

public readonly record struct OperationWarning(string Code, string Message);

public sealed record CommandFailure(string Code, string Message);

public sealed class CommandResult
{
    private CommandResult(
        bool ok,
        IReadOnlyList<OperationWarning> warnings,
        CommandFailure? failure
    )
    {
        Succeeded = ok;
        Warnings = warnings;
        Failure = failure;
    }

    public bool Succeeded { get; }
    public IReadOnlyList<OperationWarning> Warnings { get; }
    public CommandFailure? Failure { get; }

    public static CommandResult Ok(IReadOnlyList<OperationWarning>? warnings = null) =>
        new(true, warnings ?? [], null);

    public static CommandResult Fail(CommandFailure failure) => new(false, [], failure);
}

public abstract class DocumentCommand
{
    public abstract string DisplayName { get; } // history-panel name (FR-HIST-02)

    // Rebuild the revision tree and return the next DocumentRevision (via ctx.With); throw a
    // ImagingException to fail cleanly (the document stays on its current revision).
    protected internal abstract DocumentRevision Apply(CommandContext ctx);
}
