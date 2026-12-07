using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Darkraise.Net.Http;
using Darkraise.Telegram.Keyboards;
using Darkraise.Telegram.Models;

namespace Darkraise.Telegram;

public sealed class TelegramBotClient : ITelegramBotClient
{
    private readonly RestClient _client;
    private readonly RestClient _fileClient;
    private readonly JsonSerializerOptions _jsonOptions;
    private bool _disposed;

    public TelegramBotClient(TelegramBotOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.BotToken))
            throw new ArgumentException("BotToken must be provided.", nameof(options));

        _jsonOptions = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };

        var baseUrl = $"{options.BaseApiUrl.TrimEnd('/')}/bot{options.BotToken}/";
        _client = new RestClient(
            new RestClientOptions
            {
                BaseUrl = new Uri(baseUrl),
                Timeout = options.Timeout,
                Proxy = options.Proxy,
                Retry = options.Retry,
                JsonSerializerOptions = _jsonOptions,
            }
        );

        var fileBaseUrl = $"{options.BaseApiUrl.TrimEnd('/')}/file/bot{options.BotToken}/";
        _fileClient = new RestClient(
            new RestClientOptions
            {
                BaseUrl = new Uri(fileBaseUrl),
                Timeout = options.Timeout,
                Proxy = options.Proxy,
            }
        );
    }

    public TelegramBotClient(string botToken)
        : this(new TelegramBotOptions { BotToken = botToken }) { }

    public async Task<User> GetMeAsync(CancellationToken cancellationToken = default)
    {
        return await RequestAsync<User>("getMe", cancellationToken);
    }

    public async Task<Update[]> GetUpdatesAsync(
        int? offset = null,
        int? limit = null,
        int? timeout = null,
        string[]? allowedUpdates = null,
        CancellationToken cancellationToken = default
    )
    {
        var parameters = new Dictionary<string, object>();
        if (offset.HasValue)
            parameters["offset"] = offset.Value;
        if (limit.HasValue)
            parameters["limit"] = limit.Value;
        if (timeout.HasValue)
            parameters["timeout"] = timeout.Value;
        if (allowedUpdates is not null)
            parameters["allowed_updates"] = allowedUpdates;

        return await RequestAsync<Update[]>("getUpdates", parameters, cancellationToken);
    }

    public async Task<Message> SendMessageAsync(
        long chatId,
        string text,
        ParseMode parseMode = ParseMode.None,
        bool? disableNotification = null,
        int? replyToMessageId = null,
        IReplyMarkup? replyMarkup = null,
        CancellationToken cancellationToken = default
    )
    {
        var parameters = new Dictionary<string, object> { ["chat_id"] = chatId, ["text"] = text };
        if (parseMode != ParseMode.None)
            parameters["parse_mode"] = parseMode.ToString();
        if (disableNotification.HasValue)
            parameters["disable_notification"] = disableNotification.Value;
        if (replyToMessageId.HasValue)
            parameters["reply_to_message_id"] = replyToMessageId.Value;
        if (replyMarkup is not null)
            parameters["reply_markup"] = replyMarkup;

        return await RequestAsync<Message>("sendMessage", parameters, cancellationToken);
    }

    public async Task<Message> EditMessageTextAsync(
        long chatId,
        int messageId,
        string text,
        ParseMode parseMode = ParseMode.None,
        IReplyMarkup? replyMarkup = null,
        CancellationToken cancellationToken = default
    )
    {
        var parameters = new Dictionary<string, object>
        {
            ["chat_id"] = chatId,
            ["message_id"] = messageId,
            ["text"] = text,
        };
        if (parseMode != ParseMode.None)
            parameters["parse_mode"] = parseMode.ToString();
        if (replyMarkup is not null)
            parameters["reply_markup"] = replyMarkup;

        return await RequestAsync<Message>("editMessageText", parameters, cancellationToken);
    }

    public async Task<bool> DeleteMessageAsync(long chatId, int messageId, CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, object> { ["chat_id"] = chatId, ["message_id"] = messageId };

        return await RequestAsync<bool>("deleteMessage", parameters, cancellationToken);
    }

    public async Task<Message> SendPhotoAsync(
        long chatId,
        InputFile photo,
        string? caption = null,
        ParseMode parseMode = ParseMode.None,
        bool? disableNotification = null,
        int? replyToMessageId = null,
        IReplyMarkup? replyMarkup = null,
        CancellationToken cancellationToken = default
    )
    {
        if (photo.IsStream)
        {
            return await SendMediaMultipartAsync(
                "sendPhoto",
                "photo",
                photo,
                chatId,
                caption,
                parseMode,
                disableNotification,
                replyToMessageId,
                replyMarkup,
                cancellationToken
            );
        }

        var parameters = new Dictionary<string, object> { ["chat_id"] = chatId };
        if (photo.IsFileId)
            parameters["photo"] = photo.FileId!;
        else if (photo.IsUrl)
            parameters["photo"] = photo.Url!;
        AddMediaParameters(parameters, caption, parseMode, disableNotification, replyToMessageId, replyMarkup);

        return await RequestAsync<Message>("sendPhoto", parameters, cancellationToken);
    }

    public async Task<Message> SendDocumentAsync(
        long chatId,
        InputFile document,
        string? caption = null,
        ParseMode parseMode = ParseMode.None,
        bool? disableNotification = null,
        int? replyToMessageId = null,
        IReplyMarkup? replyMarkup = null,
        CancellationToken cancellationToken = default
    )
    {
        if (document.IsStream)
        {
            return await SendMediaMultipartAsync(
                "sendDocument",
                "document",
                document,
                chatId,
                caption,
                parseMode,
                disableNotification,
                replyToMessageId,
                replyMarkup,
                cancellationToken
            );
        }

        var parameters = new Dictionary<string, object> { ["chat_id"] = chatId };
        if (document.IsFileId)
            parameters["document"] = document.FileId!;
        else if (document.IsUrl)
            parameters["document"] = document.Url!;
        AddMediaParameters(parameters, caption, parseMode, disableNotification, replyToMessageId, replyMarkup);

        return await RequestAsync<Message>("sendDocument", parameters, cancellationToken);
    }

    public async Task<Message> SendAudioAsync(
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
    )
    {
        if (audio.IsStream)
        {
            return await SendMediaMultipartAsync(
                "sendAudio",
                "audio",
                audio,
                chatId,
                caption,
                parseMode,
                disableNotification,
                replyToMessageId,
                replyMarkup,
                cancellationToken,
                extra =>
                {
                    if (duration.HasValue)
                        extra.Add(new StringContent(duration.Value.ToString(CultureInfo.InvariantCulture)), "duration");
                    if (performer is not null)
                        extra.Add(new StringContent(performer), "performer");
                    if (title is not null)
                        extra.Add(new StringContent(title), "title");
                }
            );
        }

        var parameters = new Dictionary<string, object> { ["chat_id"] = chatId };
        if (audio.IsFileId)
            parameters["audio"] = audio.FileId!;
        else if (audio.IsUrl)
            parameters["audio"] = audio.Url!;
        if (duration.HasValue)
            parameters["duration"] = duration.Value;
        if (performer is not null)
            parameters["performer"] = performer;
        if (title is not null)
            parameters["title"] = title;
        AddMediaParameters(parameters, caption, parseMode, disableNotification, replyToMessageId, replyMarkup);

        return await RequestAsync<Message>("sendAudio", parameters, cancellationToken);
    }

    public async Task<Message> SendVideoAsync(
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
    )
    {
        if (video.IsStream)
        {
            return await SendMediaMultipartAsync(
                "sendVideo",
                "video",
                video,
                chatId,
                caption,
                parseMode,
                disableNotification,
                replyToMessageId,
                replyMarkup,
                cancellationToken,
                extra =>
                {
                    if (duration.HasValue)
                        extra.Add(new StringContent(duration.Value.ToString(CultureInfo.InvariantCulture)), "duration");
                    if (width.HasValue)
                        extra.Add(new StringContent(width.Value.ToString(CultureInfo.InvariantCulture)), "width");
                    if (height.HasValue)
                        extra.Add(new StringContent(height.Value.ToString(CultureInfo.InvariantCulture)), "height");
                }
            );
        }

        var parameters = new Dictionary<string, object> { ["chat_id"] = chatId };
        if (video.IsFileId)
            parameters["video"] = video.FileId!;
        else if (video.IsUrl)
            parameters["video"] = video.Url!;
        if (duration.HasValue)
            parameters["duration"] = duration.Value;
        if (width.HasValue)
            parameters["width"] = width.Value;
        if (height.HasValue)
            parameters["height"] = height.Value;
        AddMediaParameters(parameters, caption, parseMode, disableNotification, replyToMessageId, replyMarkup);

        return await RequestAsync<Message>("sendVideo", parameters, cancellationToken);
    }

    public async Task<Message> SendVoiceAsync(
        long chatId,
        InputFile voice,
        string? caption = null,
        ParseMode parseMode = ParseMode.None,
        int? duration = null,
        bool? disableNotification = null,
        int? replyToMessageId = null,
        IReplyMarkup? replyMarkup = null,
        CancellationToken cancellationToken = default
    )
    {
        if (voice.IsStream)
        {
            return await SendMediaMultipartAsync(
                "sendVoice",
                "voice",
                voice,
                chatId,
                caption,
                parseMode,
                disableNotification,
                replyToMessageId,
                replyMarkup,
                cancellationToken,
                extra =>
                {
                    if (duration.HasValue)
                        extra.Add(new StringContent(duration.Value.ToString(CultureInfo.InvariantCulture)), "duration");
                }
            );
        }

        var parameters = new Dictionary<string, object> { ["chat_id"] = chatId };
        if (voice.IsFileId)
            parameters["voice"] = voice.FileId!;
        else if (voice.IsUrl)
            parameters["voice"] = voice.Url!;
        if (duration.HasValue)
            parameters["duration"] = duration.Value;
        AddMediaParameters(parameters, caption, parseMode, disableNotification, replyToMessageId, replyMarkup);

        return await RequestAsync<Message>("sendVoice", parameters, cancellationToken);
    }

    public async Task<Chat> GetChatAsync(long chatId, CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, object> { ["chat_id"] = chatId };
        return await RequestAsync<Chat>("getChat", parameters, cancellationToken);
    }

    public async Task<ChatMember> GetChatMemberAsync(long chatId, long userId, CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, object> { ["chat_id"] = chatId, ["user_id"] = userId };
        return await RequestAsync<ChatMember>("getChatMember", parameters, cancellationToken);
    }

    public async Task<int> GetChatMemberCountAsync(long chatId, CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, object> { ["chat_id"] = chatId };
        return await RequestAsync<int>("getChatMemberCount", parameters, cancellationToken);
    }

    public async Task<bool> AnswerCallbackQueryAsync(
        string callbackQueryId,
        string? text = null,
        bool? showAlert = null,
        string? url = null,
        int? cacheTime = null,
        CancellationToken cancellationToken = default
    )
    {
        var parameters = new Dictionary<string, object> { ["callback_query_id"] = callbackQueryId };
        if (text is not null)
            parameters["text"] = text;
        if (showAlert.HasValue)
            parameters["show_alert"] = showAlert.Value;
        if (url is not null)
            parameters["url"] = url;
        if (cacheTime.HasValue)
            parameters["cache_time"] = cacheTime.Value;

        return await RequestAsync<bool>("answerCallbackQuery", parameters, cancellationToken);
    }

    public async Task<TelegramFile> GetFileAsync(string fileId, CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, object> { ["file_id"] = fileId };
        return await RequestAsync<TelegramFile>("getFile", parameters, cancellationToken);
    }

    public async Task<Stream> DownloadFileAsync(string filePath, CancellationToken cancellationToken = default)
    {
        var request = new RestRequest(HttpMethod.Get, filePath);
        return await _fileClient.DownloadStreamAsync(request, cancellationToken);
    }

    private async Task<T> RequestAsync<T>(string method, CancellationToken cancellationToken)
    {
        var response = await CreateRequest(method).ExecuteAsync(cancellationToken);

        return HandleResponse<T>(response);
    }

    private async Task<T> RequestAsync<T>(
        string method,
        Dictionary<string, object> parameters,
        CancellationToken cancellationToken
    )
    {
        var body = JsonSerializer.Serialize(parameters, typeof(Dictionary<string, object>), TelegramJsonContext.Default);
        var response = await CreateRequest(method).WithStringBody(body, ContentType.Json).ExecuteAsync(cancellationToken);

        return HandleResponse<T>(response);
    }

    private RestRequestBuilder CreateRequest(string method)
    {
        var request = _client.Post(method).AcceptJson();
        return method.StartsWith("get", StringComparison.Ordinal) ? request.WithSafeToRetry() : request;
    }

    private static T HandleResponse<T>(RestResponse response)
    {
        if (response.ErrorException is not null && response.Content is null)
            throw response.ErrorException;

        if (response.Content is null)
            throw new TelegramException(0, "Empty response from Telegram API.");

        ApiResponse<T>? apiResponse;
        try
        {
            apiResponse = (ApiResponse<T>?)
                JsonSerializer.Deserialize(response.Content, typeof(ApiResponse<T>), TelegramJsonContext.Default);
        }
        catch (JsonException ex)
        {
            // Proxies and gateways in front of the API answer with HTML error pages. Letting the
            // raw JsonException out tells the caller nothing about the status code that caused it.
            throw new TelegramException(
                (int)response.StatusCode,
                $"Telegram API returned a non-JSON response ({(int)response.StatusCode}): {Excerpt(response.Content)}",
                ex
            );
        }

        if (apiResponse is null)
            throw new TelegramException(0, "Failed to deserialize Telegram API response.");

        if (!apiResponse.Ok)
            throw new TelegramException(apiResponse.ErrorCode ?? 0, apiResponse.Description ?? "Unknown error");

        return apiResponse.Result
            ?? throw new TelegramException(0, $"Telegram API returned ok=true but result was null for type {typeof(T).Name}.");
    }

    private async Task<Message> SendMediaMultipartAsync(
        string method,
        string mediaField,
        InputFile inputFile,
        long chatId,
        string? caption,
        ParseMode parseMode,
        bool? disableNotification,
        int? replyToMessageId,
        IReplyMarkup? replyMarkup,
        CancellationToken cancellationToken,
        Action<MultipartFormDataContent>? configureExtra = null
    )
    {
        var response = await _client
            .Post(method)
            .AcceptJson()
            .WithMultipartBody(form =>
            {
                form.Add(new StringContent(chatId.ToString(CultureInfo.InvariantCulture)), "chat_id");
                form.Add(new StreamContent(inputFile.Content!), mediaField, inputFile.FileName!);

                if (caption is not null)
                    form.Add(new StringContent(caption), "caption");
                if (parseMode != ParseMode.None)
                    form.Add(new StringContent(parseMode.ToString()), "parse_mode");
                if (disableNotification.HasValue)
                    form.Add(new StringContent(disableNotification.Value.ToString().ToLowerInvariant()), "disable_notification");
                if (replyToMessageId.HasValue)
                    form.Add(
                        new StringContent(replyToMessageId.Value.ToString(CultureInfo.InvariantCulture)),
                        "reply_to_message_id"
                    );
                if (replyMarkup is not null)
                    form.Add(
                        new StringContent(
                            JsonSerializer.Serialize(replyMarkup, replyMarkup.GetType(), TelegramJsonContext.Default)
                        ),
                        "reply_markup"
                    );

                configureExtra?.Invoke(form);
            })
            .ExecuteAsync(cancellationToken);

        return HandleResponse<Message>(response);
    }

    private static void AddMediaParameters(
        Dictionary<string, object> parameters,
        string? caption,
        ParseMode parseMode,
        bool? disableNotification,
        int? replyToMessageId,
        IReplyMarkup? replyMarkup
    )
    {
        if (caption is not null)
            parameters["caption"] = caption;
        if (parseMode != ParseMode.None)
            parameters["parse_mode"] = parseMode.ToString();
        if (disableNotification.HasValue)
            parameters["disable_notification"] = disableNotification.Value;
        if (replyToMessageId.HasValue)
            parameters["reply_to_message_id"] = replyToMessageId.Value;
        if (replyMarkup is not null)
            parameters["reply_markup"] = replyMarkup;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _client.Dispose();
        _fileClient.Dispose();
    }

    /// <summary>Trims a response body down to something safe to put in an exception message.</summary>
    private static string Excerpt(string content)
    {
        const int MaxLength = 200;
        var collapsed = content.Trim().ReplaceLineEndings(" ");
        return collapsed.Length <= MaxLength ? collapsed : collapsed[..MaxLength] + "...";
    }
}
