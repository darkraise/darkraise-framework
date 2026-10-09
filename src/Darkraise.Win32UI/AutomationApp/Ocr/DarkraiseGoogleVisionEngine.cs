using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Serialization;
using Darkraise.Win32UI.Automation;
using Darkraise.Win32UI.Automation.Ocr;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.AutomationApp.Ocr.Google;

namespace Darkraise.Win32UI.AutomationApp.Ocr;

public class DarkraiseGoogleVisionEngine : IOcrEngine
{
    private readonly string _apiKey;
    private readonly HttpClient _httpClient;

    public string? Features { get; set; }
    public string? ImageContext { get; set; }

    public DarkraiseGoogleVisionEngine(string apiKey, HttpClient? httpClient = null)
    {
        _apiKey = apiKey;
        _httpClient = httpClient ?? new HttpClient();
    }

    public OcrWord[] Recognize(byte[] pngImageData, double scale)
    {
        var url = "https://vision.googleapis.com/v1/images:annotate?key=" + _apiKey;
        var featuresText = Features ?? "DOCUMENT_TEXT_DETECTION";
        if (!featuresText.StartsWith('{'))
            featuresText = "{ \"type\": \"" + featuresText + "\" }";

        var imageContextJson = string.IsNullOrEmpty(ImageContext) ? "" : ",\r\n      \"imageContext\": " + ImageContext;

        var json =
            $"{{\r\n  \"requests\": [\r\n    {{\r\n      \"features\": [\r\n        {featuresText}\r\n      ],\r\n      \"image\": {{\r\n        \"content\": \"{Convert.ToBase64String(pngImageData)}\"\r\n      }}{imageContextJson}\r\n    }}\r\n  ]\r\n}}";

        var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        request.Headers.Add("Accept-Encoding", "br, gzip, deflate");

        var response = _httpClient.Send(request);
        if (!response.IsSuccessStatusCode)
        {
            var errorText = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            throw new AutomationException($"Google Vision API error: {response.StatusCode} - {errorText}");
        }

        var ocrResponse = response
            .Content.ReadFromJsonAsync(GoogleOcrJsonContext.Default.GoogleOcrResponse)
            .GetAwaiter()
            .GetResult();
        return ParseResponse(ocrResponse, scale);
    }

    private static OcrWord[] ParseResponse(GoogleOcrResponse? response, double scale)
    {
        if (response == null || response.Responses.Length == 0 || response.Responses[0].TextAnnotations.Length == 0)
            return [];

        List<OcrWord> list = [];
        var fullText = response.Responses[0].TextAnnotations[0].Description;
        var linebreakIndex = 0;
        for (int i = 1; i < response.Responses[0].TextAnnotations.Length; i++)
        {
            var word = response.Responses[0].TextAnnotations[i].Description;
            if (word == null)
                continue;

            var positionInFull = fullText.IndexOf(word, linebreakIndex, StringComparison.Ordinal);
            if (positionInFull < 0)
                positionInFull = linebreakIndex;

            var separator = fullText[linebreakIndex..positionInFull];
            linebreakIndex = positionInFull + word.Length;
            if (separator == "\n")
                separator = "\r\n";

            list.Add(
                new OcrWord(
                    separator,
                    word,
                    PolygonsToRect(response.Responses[0].TextAnnotations[i].BoundingPoly.Vertices),
                    scale
                )
            );
        }

        return [.. list];
    }

    private static AutoRect PolygonsToRect(Vertex[] vertices)
    {
        return IOcrEngine.PolyToRect(
            vertices[0].X,
            vertices[0].Y,
            vertices[1].X,
            vertices[1].Y,
            vertices[2].X,
            vertices[2].Y,
            vertices[3].X,
            vertices[3].Y
        );
    }
}

// Source-generated metadata for the Google Vision response shapes so deserialization works under
// trimming / NativeAOT. Mirrors the implicit System.Net.Http.Json web defaults (camelCase naming,
// case-insensitive matching) previously used by the reflection-based ReadFromJsonAsync<T> overload.
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    NumberHandling = JsonNumberHandling.AllowReadingFromString
)]
[JsonSerializable(typeof(GoogleOcrResponse))]
[JsonSerializable(typeof(AnnotateImageResponse))]
[JsonSerializable(typeof(EntityAnnotation))]
[JsonSerializable(typeof(BoundingPoly))]
[JsonSerializable(typeof(Vertex))]
internal sealed partial class GoogleOcrJsonContext : JsonSerializerContext;
