using System.Net.Http.Json;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Darkraise.Win32UI.Automation;
using Darkraise.Win32UI.Automation.Ocr;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.AutomationApp.Ocr.Uploaders;

namespace Darkraise.Win32UI.AutomationApp.Ocr;

public class DarkraiseAzureVisionEngine(
    string endpointUrl,
    string apiKey,
    IImageUploader imageUploader,
    HttpClient? httpClient = null
) : IOcrEngine
{
    // IOcrEngine has no disposal boundary; the default transport lives for the process.
    private static readonly HttpClient DefaultClient = new(CreateDefaultHandler());
    private readonly HttpClient _httpClient = httpClient ?? DefaultClient;

    // A process-lifetime client must still recycle pooled connections, or DNS changes never reach it.
    internal static SocketsHttpHandler CreateDefaultHandler() => new() { PooledConnectionLifetime = TimeSpan.FromMinutes(2) };

    public OcrWord[] Recognize(byte[] pngImageData, double scale)
    {
        var imageUrl = imageUploader.UploadAsync(Convert.ToBase64String(pngImageData)).GetAwaiter().GetResult();
        var url =
            endpointUrl
            + "computervision/imageanalysis:analyze?features=read&model-version=2023-10-01&language=en&api-version=2024-02-01";
        // Serialized, not concatenated: a URL containing a quote or backslash would otherwise
        // produce malformed JSON (or smuggle extra fields into the request body).
        var json = JsonSerializer.Serialize(
            new Dictionary<string, string> { ["url"] = imageUrl },
            AzureOcrJsonContext.Default.DictionaryStringString
        );

        HttpRequestMessage? request = null;
        HttpResponseMessage? response = null;
        ExceptionDispatchInfo? failure = null;
        OcrWord[] words = [];
        try
        {
            request = new HttpRequestMessage(HttpMethod.Post, url);
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
            request.Headers.Add("Ocp-Apim-Subscription-Key", apiKey);

            response = _httpClient.Send(request);
            if (!response.IsSuccessStatusCode)
            {
                var errorText = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                throw new AutomationException($"Azure Vision API error: {response.StatusCode} - {errorText}");
            }
            var ocrResponse = response
                .Content.ReadFromJsonAsync(AzureOcrJsonContext.Default.AzureOcrResponse)
                .GetAwaiter()
                .GetResult();
            if (ocrResponse is not null)
                words = ParseResponse(ocrResponse, scale);
        }
        catch (Exception exception)
        {
            failure = ExceptionDispatchInfo.Capture(exception);
        }

        try
        {
            response?.Dispose();
        }
        catch (Exception exception)
        {
            failure ??= ExceptionDispatchInfo.Capture(exception);
        }
        try
        {
            request?.Dispose();
        }
        catch (Exception exception)
        {
            failure ??= ExceptionDispatchInfo.Capture(exception);
        }
        failure?.Throw();
        return words;
    }

    private static OcrWord[] ParseResponse(AzureOcrResponse ocrResponse, double scale)
    {
        List<OcrWord> list = [];
        var firstLine = true;
        foreach (var line in ocrResponse.readResult.blocks.SelectMany(x => x.lines))
        {
            for (int i = 0; i < line.words.Length; i++)
            {
                string separator = " ";
                if (firstLine)
                {
                    firstLine = false;
                    if (i == 0)
                        separator = "";
                }
                else
                {
                    if (i == 0)
                        separator = "\r\n";
                }

                list.Add(new OcrWord(separator, line.words[i].text, PolygonToRect(line.words[i].boundingPolygon), scale));
            }
        }

        return [.. list];
    }

    private static AutoRect PolygonToRect(AzurePoint[] boundingPolygons)
    {
        if (boundingPolygons.Length != 4)
            throw new ArgumentException("Bounding polygon must have 4 points.");

        return IOcrEngine.PolyToRect(
            boundingPolygons[0].x,
            boundingPolygons[0].y,
            boundingPolygons[1].x,
            boundingPolygons[1].y,
            boundingPolygons[2].x,
            boundingPolygons[2].y,
            boundingPolygons[3].x,
            boundingPolygons[3].y
        );
    }
}

public class AzureOcrResponse
{
    public ReadResult readResult { get; set; } = new();
}

public class ReadResult
{
    public AzureOcrBlock[] blocks { get; set; } = [];
}

public class AzureOcrBlock
{
    public AzureOcrText[] lines { get; set; } = [];
}

public class AzureOcrText
{
    public string text { get; set; } = string.Empty;
    public AzurePoint[] boundingPolygon { get; set; } = [];
    public AzureOcrText[] words { get; set; } = [];
    public double confidence { get; set; }
}

public class AzurePoint
{
    public int x { get; set; }
    public int y { get; set; }
}

// Source-generated metadata for the Azure Vision request and response shapes to support
// trimming / NativeAOT. Mirrors the implicit System.Net.Http.Json web defaults (camelCase naming,
// case-insensitive matching) previously used by the reflection-based ReadFromJsonAsync<T> overload.
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    NumberHandling = JsonNumberHandling.AllowReadingFromString
)]
[JsonSerializable(typeof(AzureOcrResponse))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(ReadResult))]
[JsonSerializable(typeof(AzureOcrBlock))]
[JsonSerializable(typeof(AzureOcrText))]
[JsonSerializable(typeof(AzurePoint))]
[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class AzureOcrJsonContext : JsonSerializerContext;
