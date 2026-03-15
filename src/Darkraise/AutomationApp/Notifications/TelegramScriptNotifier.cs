using System.Net;
using Darkraise.AutomationApp.Options;
using Darkraise.Telegram;
using Darkraise.Telegram.Models;

namespace Darkraise.AutomationApp.Notifications;

public class TelegramScriptNotifier(ITelegramBotClient telegramClient, AutomationOptions options)
    : IScriptNotifier
{
    public async Task NotifyAsync(
        ScriptNotificationContext context,
        CancellationToken cancellationToken = default
    )
    {
        var chatId = options.TelegramChatId;
        if (string.IsNullOrEmpty(chatId))
            return;

        if (!long.TryParse(chatId, out var chatIdValue))
            return;

        var scriptName = WebUtility.HtmlEncode(context.ScriptName);
        var stopReason = WebUtility.HtmlEncode(context.StopReason.ToString());
        var details = WebUtility.HtmlEncode(context.Details ?? "No additional details provided.");

        var text =
            $"<strong>Script [{scriptName}] stopped at {context.Timestamp} "
            + $"with reason <i>{stopReason}</i></strong>\n"
            + details;

        await telegramClient.SendMessageAsync(
            chatId: chatIdValue,
            text: text,
            parseMode: ParseMode.Html,
            cancellationToken: cancellationToken
        );
    }
}
