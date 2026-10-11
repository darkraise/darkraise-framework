using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Darkraise.Win32UI.Automation;

namespace Darkraise.Win32UI.AutomationApp.Ocr.Uploaders;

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
        var body = await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode)
        {
            // Returning an empty string here made the caller send a blank image URL to the OCR
            // service, which then failed with an unrelated error.
            throw new AutomationException($"Cloudinary upload failed: {(int)response.StatusCode} - {body}");
        }

        var json = JsonNode.Parse(body);
        var url = json?["url"]?.ToString();

        if (string.IsNullOrEmpty(url))
            throw new AutomationException("Cloudinary upload succeeded but returned no URL.");

        return url;
    }

    [SuppressMessage(
        "Security",
        "CA5350",
        Justification = "Cloudinary's upload API signs requests with SHA-1 unless the account is configured otherwise; the algorithm is the remote service's."
    )]
    private static string GenerateSignature(string requestParams)
    {
        var hash = SHA1.HashData(Encoding.UTF8.GetBytes(requestParams));
        return Convert.ToHexStringLower(hash);
    }
}
