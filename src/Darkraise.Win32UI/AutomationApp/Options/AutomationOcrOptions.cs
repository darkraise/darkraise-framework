namespace Darkraise.Win32UI.AutomationApp.Options;

public class AutomationOcrOptions
{
    public string? AzureFormRecognizerEndpoint { get; set; }
    public string? AzureFormRecognizerKey { get; set; }
    public string? AzureVisionEndpoint { get; set; }
    public string? AzureVisionKey { get; set; }
    public string? CloudinaryApiKey { get; set; }
    public string? CloudinaryApiSecret { get; set; }
    public string? CloudinaryUploadUrl { get; set; }
    public List<GoogleCloudApiKeyConfig> GoogleApiKeys { get; set; } = [];
}

public class GoogleCloudApiKeyConfig
{
    public required string Key { get; set; }
    public required string Email { get; set; }
    public DateTime? TrialStarted { get; set; }
}
