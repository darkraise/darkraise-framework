namespace Darkraise.Net.Http.Serialization;

public interface IContentSerializer
{
    string ContentType { get; }

    string Serialize<T>(T value);

    T? Deserialize<T>(string content);

    HttpContent ToHttpContent<T>(T value);
}
