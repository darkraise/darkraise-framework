namespace Darkraise.Testing.Platform;

internal sealed record SessionOutcome(bool IsSuccess, string? ErrorMessage, bool ForceExit);
