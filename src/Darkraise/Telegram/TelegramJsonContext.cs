using System.Text.Json.Serialization;
using Darkraise.Telegram.Keyboards;
using Darkraise.Telegram.Models;

namespace Darkraise.Telegram;

/// <summary>
/// Source-generated JSON metadata for the Telegram Bot API models, so the bot client works under
/// NativeAOT / trimming (where reflection-based serialization is disabled). Mirrors the client's
/// runtime <see cref="System.Text.Json.JsonSerializerOptions"/> exactly: snake_case property naming
/// and null-value omission, so the wire format is identical across AOT and JIT builds.
///
/// Request bodies are <see cref="Dictionary{TKey, TValue}"/> of boxed primitive/keyboard values; the
/// primitive and <see cref="IReplyMarkup"/> implementation types are declared so the polymorphic
/// <c>object</c> values resolve through this context at runtime instead of via reflection.
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
)]
[JsonSerializable(typeof(ApiResponse<User>))]
[JsonSerializable(typeof(ApiResponse<Update[]>))]
[JsonSerializable(typeof(ApiResponse<Message>))]
[JsonSerializable(typeof(ApiResponse<Chat>))]
[JsonSerializable(typeof(ApiResponse<ChatMember>))]
[JsonSerializable(typeof(ApiResponse<TelegramFile>))]
[JsonSerializable(typeof(ApiResponse<bool>))]
[JsonSerializable(typeof(ApiResponse<int>))]
[JsonSerializable(typeof(Update))]
[JsonSerializable(typeof(Message))]
[JsonSerializable(typeof(User))]
[JsonSerializable(typeof(Chat))]
[JsonSerializable(typeof(ChatMember))]
[JsonSerializable(typeof(CallbackQuery))]
[JsonSerializable(typeof(TelegramFile))]
[JsonSerializable(typeof(MessageEntity))]
[JsonSerializable(typeof(PhotoSize))]
[JsonSerializable(typeof(Document))]
[JsonSerializable(typeof(Models.Audio))]
[JsonSerializable(typeof(Models.Video))]
[JsonSerializable(typeof(Voice))]
[JsonSerializable(typeof(Dictionary<string, object>))]
[JsonSerializable(typeof(InlineKeyboardMarkup))]
[JsonSerializable(typeof(ReplyKeyboardMarkup))]
[JsonSerializable(typeof(ReplyKeyboardRemove))]
[JsonSerializable(typeof(ForceReply))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(long))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(bool))]
internal sealed partial class TelegramJsonContext : JsonSerializerContext;
