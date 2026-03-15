using System.Text.Json.Serialization;

namespace Darkraise.Telegram.Commands;

public sealed class BotCommand
{
    [JsonPropertyName("command")]
    public string Command { get; set; } = "";

    [JsonPropertyName("description")]
    public string Description { get; set; } = "";

    public BotCommand() { }

    public BotCommand(string command, string description)
    {
        Command = command;
        Description = description;
    }
}
