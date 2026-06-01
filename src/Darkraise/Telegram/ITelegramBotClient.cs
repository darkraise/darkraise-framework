using Darkraise.Telegram.Keyboards;
using Darkraise.Telegram.Models;

namespace Darkraise.Telegram;

public interface ITelegramBotClient : IDisposable
{
    Task<User> GetMeAsync(CancellationToken cancellationToken = default);

    Task<Update[]> GetUpdatesAsync(
        int? offset = null,
        int? limit = null,
        int? timeout = null,
        string[]? allowedUpdates = null,
        CancellationToken cancellationToken = default
    );

    Task<Message> SendMessageAsync(
        long chatId,
        string text,
        ParseMode parseMode = ParseMode.None,
        bool? disableNotification = null,
        int? replyToMessageId = null,
        IReplyMarkup? replyMarkup = null,
        CancellationToken cancellationToken = default
    );

    Task<Message> EditMessageTextAsync(
        long chatId,
        int messageId,
        string text,
        ParseMode parseMode = ParseMode.None,
        IReplyMarkup? replyMarkup = null,
        CancellationToken cancellationToken = default
    );

    Task<bool> DeleteMessageAsync(long chatId, int messageId, CancellationToken cancellationToken = default);

    Task<Message> SendPhotoAsync(
        long chatId,
        InputFile photo,
        string? caption = null,
        ParseMode parseMode = ParseMode.None,
        bool? disableNotification = null,
        int? replyToMessageId = null,
        IReplyMarkup? replyMarkup = null,
        CancellationToken cancellationToken = default
    );

    Task<Message> SendDocumentAsync(
        long chatId,
        InputFile document,
        string? caption = null,
        ParseMode parseMode = ParseMode.None,
        bool? disableNotification = null,
        int? replyToMessageId = null,
        IReplyMarkup? replyMarkup = null,
        CancellationToken cancellationToken = default
    );

    Task<Message> SendAudioAsync(
        long chatId,
        InputFile audio,
        string? caption = null,
        ParseMode parseMode = ParseMode.None,
        int? duration = null,
        string? performer = null,
        string? title = null,
        bool? disableNotification = null,
        int? replyToMessageId = null,
        IReplyMarkup? replyMarkup = null,
        CancellationToken cancellationToken = default
    );

    Task<Message> SendVideoAsync(
        long chatId,
        InputFile video,
        string? caption = null,
        ParseMode parseMode = ParseMode.None,
        int? duration = null,
        int? width = null,
        int? height = null,
        bool? disableNotification = null,
        int? replyToMessageId = null,
        IReplyMarkup? replyMarkup = null,
        CancellationToken cancellationToken = default
    );

    Task<Message> SendVoiceAsync(
        long chatId,
        InputFile voice,
        string? caption = null,
        ParseMode parseMode = ParseMode.None,
        int? duration = null,
        bool? disableNotification = null,
        int? replyToMessageId = null,
        IReplyMarkup? replyMarkup = null,
        CancellationToken cancellationToken = default
    );

    Task<Chat> GetChatAsync(long chatId, CancellationToken cancellationToken = default);

    Task<ChatMember> GetChatMemberAsync(long chatId, long userId, CancellationToken cancellationToken = default);

    Task<int> GetChatMemberCountAsync(long chatId, CancellationToken cancellationToken = default);

    Task<bool> AnswerCallbackQueryAsync(
        string callbackQueryId,
        string? text = null,
        bool? showAlert = null,
        string? url = null,
        int? cacheTime = null,
        CancellationToken cancellationToken = default
    );

    Task<TelegramFile> GetFileAsync(string fileId, CancellationToken cancellationToken = default);

    Task<Stream> DownloadFileAsync(string filePath, CancellationToken cancellationToken = default);
}
