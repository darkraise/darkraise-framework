namespace Darkraise.Telegram.Commands;

public interface ICommandHandler
{
    string Command { get; }
    Task HandleAsync(CommandContext context, CancellationToken cancellationToken = default);
}
