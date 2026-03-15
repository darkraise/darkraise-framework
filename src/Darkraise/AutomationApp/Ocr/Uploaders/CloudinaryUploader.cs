using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Darkraise.AutomationApp.Ocr.Uploaders;

public class CloudinaryUploader(string apiKey, string apiSecret, string apiUrl, HttpClient? httpClient = null) : IImageUploader
{
    private readonly HttpClient _httpClient = httpClient ?? new HttpClient();

    public async Task<string> UploadAsync(string base64Image)
    {
        var timestamp = $"{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}";
        var requestParams = $"timestamp={timestamp}{apiSecret}";
        var signature = GenerateSignature(requestParams);

        var request = new HttpRequestMessage(HttpMethod.Post, apiUrl);
        request.Headers.Add("Accept", "application/json");

        var file = $"data:image/png;base64,{base64Image}";
        var content = new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                { "api_key", apiKey },
                { "signature", signature },
                { "timestamp", timestamp },
                { "file", file },
            }
        );
        request.Content = content;

        var response = await _httpClient.SendAsync(request);
        var json = JsonNode.Parse(await response.Content.ReadAsByteArrayAsync());
        if (json == null)
            return string.Empty;

        return json["url"]?.ToString() ?? string.Empty;
    }

    private static string GenerateSignature(string requestParams)
    {
        var hash = SHA1.HashData(Encoding.UTF8.GetBytes(requestParams));
        return Convert.ToHexString(hash).ToLower();
    }
}
