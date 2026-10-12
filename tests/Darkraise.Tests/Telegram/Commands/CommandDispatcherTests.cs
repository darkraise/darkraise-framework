using Darkraise.Telegram;
using Darkraise.Telegram.Commands;
using Darkraise.Telegram.Models;
using Darkraise.Telegram.Polling;

namespace Darkraise.Tests.Telegram.Commands;

public class CommandDispatcherTests
{
    [Fact]
    public async Task HandleUpdate_RoutesToCorrectHandler()
    {
        var handled = false;
        var dispatcher = new CommandDispatcher().AddCommand(
            new TestCommandHandler(
                "start",
                ctx =>
                {
                    handled = true;
                    return Task.CompletedTask;
                }
            )
        );

        var update = CreateCommandUpdate("/start", "bot_command");
        await dispatcher.HandleUpdateAsync(null!, update, CancellationToken.None);

        Assert.True(handled);
    }

    [Fact]
    public async Task HandleUpdate_PassesArguments()
    {
        string? receivedArgs = null;
        var dispatcher = new CommandDispatcher().AddCommand(
            new TestCommandHandler(
                "echo",
                ctx =>
                {
                    receivedArgs = ctx.Arguments;
                    return Task.CompletedTask;
                }
            )
        );

        var update = CreateCommandUpdate("/echo hello world", "bot_command");
        await dispatcher.HandleUpdateAsync(null!, update, CancellationToken.None);

        Assert.Equal("hello world", receivedArgs);
    }

    [Fact]
    public async Task HandleUpdate_CaseInsensitive()
    {
        var handled = false;
        var dispatcher = new CommandDispatcher().AddCommand(
            new TestCommandHandler(
                "START",
                ctx =>
                {
                    handled = true;
                    return Task.CompletedTask;
                }
            )
        );

        var update = CreateCommandUpdate("/start", "bot_command");
        await dispatcher.HandleUpdateAsync(null!, update, CancellationToken.None);

        Assert.True(handled);
    }

    [Fact]
    public async Task HandleUpdate_StripsAtBotname()
    {
        var handled = false;
        var dispatcher = new CommandDispatcher().AddCommand(
            new TestCommandHandler(
                "help",
                ctx =>
                {
                    handled = true;
                    return Task.CompletedTask;
                }
            )
        );

        var update = CreateCommandUpdate("/help@mybot", "bot_command");
        await dispatcher.HandleUpdateAsync(null!, update, CancellationToken.None);

        Assert.True(handled);
    }

    [Fact]
    public async Task HandleUpdate_UnknownCommand_CallsUnhandled()
    {
        var unhandledCalled = false;
        var dispatcher = new CommandDispatcher().OnUnhandled(
            (client, update, ct) =>
            {
                unhandledCalled = true;
                return Task.CompletedTask;
            }
        );

        var update = CreateCommandUpdate("/unknown", "bot_command");
        await dispatcher.HandleUpdateAsync(null!, update, CancellationToken.None);

        Assert.True(unhandledCalled);
    }

    [Fact]
    public async Task HandleUpdate_NonCommand_CallsUnhandled()
    {
        var unhandledCalled = false;
        var dispatcher = new CommandDispatcher()
            .AddCommand(new TestCommandHandler("start", _ => Task.CompletedTask))
            .OnUnhandled(
                (client, update, ct) =>
                {
                    unhandledCalled = true;
                    return Task.CompletedTask;
                }
            );

        var update = new Update
        {
            UpdateId = 1,
            Message = new Message
            {
                MessageId = 1,
                Text = "just a regular message",
                Chat = new Chat { Id = 123 },
            },
        };
        await dispatcher.HandleUpdateAsync(null!, update, CancellationToken.None);

        Assert.True(unhandledCalled);
    }

    [Fact]
    public async Task HandleUpdate_NullMessage_CallsUnhandled()
    {
        var unhandledCalled = false;
        var dispatcher = new CommandDispatcher().OnUnhandled(
            (client, update, ct) =>
            {
                unhandledCalled = true;
                return Task.CompletedTask;
            }
        );

        var update = new Update { UpdateId = 1 };
        await dispatcher.HandleUpdateAsync(null!, update, CancellationToken.None);

        Assert.True(unhandledCalled);
    }

    [Fact]
    public async Task HandleError_ReturnsCompletedTask()
    {
        var dispatcher = new CommandDispatcher();
        await dispatcher.HandleErrorAsync(null!, new InvalidOperationException("test"), CancellationToken.None);
        // Should not throw
    }

    private static Update CreateCommandUpdate(string text, string entityType)
    {
        var commandText = text.Split(' ')[0];
        return new Update
        {
            UpdateId = 1,
            Message = new Message
            {
                MessageId = 1,
                Text = text,
                Chat = new Chat { Id = 123 },
                Entities =
                [
                    new MessageEntity
                    {
                        Type = entityType,
                        Offset = 0,
                        Length = commandText.Length,
                    },
                ],
            },
        };
    }

    private sealed class TestCommandHandler(string command, Func<CommandContext, Task> handler) : ICommandHandler
    {
        public string Command => command;

        public Task HandleAsync(CommandContext context, CancellationToken cancellationToken = default)
        {
            return handler(context);
        }
    }
}
