using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Darkraise.RateLimitation.Notion.Models;

namespace Darkraise.RateLimitation.Notion;

public partial class NotionApiClient(HttpClient httpClient, NotionApiOptions options)
{
    public void SetupHttpClient()
    {
        if (httpClient.BaseAddress == null)
        {
            httpClient.BaseAddress = new Uri(options.BaseUrl);
        }
        if (httpClient.DefaultRequestHeaders.Accept.Count == 0)
        {
            httpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        }
        if (!httpClient.DefaultRequestHeaders.Contains("Authorization"))
        {
            httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {options.ApiKey}");
        }
        if (!httpClient.DefaultRequestHeaders.Contains("Notion-Version"))
        {
            httpClient.DefaultRequestHeaders.Add("Notion-Version", "2022-06-28");
        }
    }

    public async Task<List<Page>> GetAllPages(CancellationToken cancellationToken = default)
    {
        var url = $"{ApiEndpoints.Database}/{options.DatabaseId}/query";
        var response = await httpClient.PostAsJsonAsync(
            url,
            new DatabaseQueryRequest(),
            NotionJsonContext.Default.DatabaseQueryRequest,
            cancellationToken
        );
        response.EnsureSuccessStatusCode();
        var queryResult = await response.Content.ReadFromJsonAsync(NotionJsonContext.Default.QueryResult, cancellationToken);
        var pages = queryResult?.Results ?? [];

        return pages;
    }

    public async Task<Page?> GetPage(string pageId, CancellationToken cancellationToken = default)
    {
        ValidatePageId(pageId);
        var url = $"{ApiEndpoints.Page}/{Uri.EscapeDataString(pageId)}";

        var response = await httpClient.GetAsync(url, cancellationToken);
        response.EnsureSuccessStatusCode();
        var page = await response.Content.ReadFromJsonAsync(NotionJsonContext.Default.Page, cancellationToken);

        return page;
    }

    public async Task<Page?> GetPageByTitle(string pageTitle, CancellationToken cancellationToken = default)
    {
        var url = $"{ApiEndpoints.Database}/{options.DatabaseId}/query";
        var filter = new DatabaseQueryRequest
        {
            Filter = new NotionQueryFilter
            {
                Property = "Service Name",
                Title = new TitleEqualsFilter { EqualsValue = pageTitle },
            },
        };

        var queryResponse = await httpClient.PostAsJsonAsync(
            url,
            filter,
            NotionJsonContext.Default.DatabaseQueryRequest,
            cancellationToken
        );
        queryResponse.EnsureSuccessStatusCode();
        var queryResult = await queryResponse.Content.ReadFromJsonAsync(NotionJsonContext.Default.QueryResult, cancellationToken);
        var page = queryResult?.Results.FirstOrDefault();

        return page;
    }

    public async Task<Page?> CreatePage(
        string databaseId,
        Dictionary<string, Property> properties,
        CancellationToken cancellationToken = default
    )
    {
        var url = $"{ApiEndpoints.Page}";
        var newPage = new Page
        {
            Object = "page",
            Parent = new Parent { Type = "database_id", DatabaseId = databaseId },
            Properties = properties,
        };

        var response = await httpClient.PostAsJsonAsync(url, newPage, NotionJsonContext.Default.Page, cancellationToken);
        response.EnsureSuccessStatusCode();
        var page = await response.Content.ReadFromJsonAsync(NotionJsonContext.Default.Page, cancellationToken);

        return page;
    }

    public async Task<Page?> UpdatePage(
        string pageId,
        Dictionary<string, Property> properties,
        CancellationToken cancellationToken = default
    )
    {
        ValidatePageId(pageId);
        var url = $"{ApiEndpoints.Page}/{Uri.EscapeDataString(pageId)}";
        var updatedPage = new Page { Properties = properties };
        var response = await httpClient.PatchAsJsonAsync(url, updatedPage, NotionJsonContext.Default.Page, cancellationToken);
        response.EnsureSuccessStatusCode();
        var page = await response.Content.ReadFromJsonAsync(NotionJsonContext.Default.Page, cancellationToken);

        return page;
    }

    private static partial class Validation
    {
        // Notion page IDs are UUIDs: 32 hex chars with optional dashes
        [GeneratedRegex(@"^[0-9a-fA-F\-]{32,36}$")]
        internal static partial Regex NotionIdPattern();
    }

    private static void ValidatePageId(string pageId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pageId);
        if (!Validation.NotionIdPattern().IsMatch(pageId))
        {
            throw new ArgumentException($"Invalid Notion page ID format: {pageId}", nameof(pageId));
        }
    }
}
