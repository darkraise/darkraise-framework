using Darkraise.AutomationApp.Options;
using Darkraise.Logging;

namespace Darkraise.AutomationApp.Ocr;

public class GoogleCloudApiKey(string key, string email, DateTime? trialStarted = null)
{
    public string Key => key;
    public string Email => email;
    public DateTime? TrialStarted => trialStarted;

    public static implicit operator GoogleCloudApiKey((string key, string email) value) =>
        new(value.key, value.email);

    public static implicit operator GoogleCloudApiKey((string key, string email, DateTime trialStarted) value) =>
        new(value.key, value.email, value.trialStarted);
}

public class OcrGoogleCloudFactory
{
    private readonly ISimpleLogger _logger;
    private int _currentKeyIndex;
    private int _currentFeatureIndex;
    private readonly GoogleCloudApiKey[] _apiKeys;

    private static readonly string[] AvailableFeatures = ["TEXT_DETECTION", "DOCUMENT_TEXT_DETECTION"];

    private readonly Dictionary<string, DarkraiseGoogleVisionEngine> _apiInstances;

    public OcrGoogleCloudFactory(ISimpleLogger logger, IEnumerable<GoogleCloudApiKeyConfig> apiKeys)
    {
        _logger = logger;
        _apiKeys = apiKeys
            .Select(k => new GoogleCloudApiKey(k.Key, k.Email, k.TrialStarted))
            .ToArray();
        _apiInstances = _apiKeys.ToDictionary(
            k => k.Key,
            k => new DarkraiseGoogleVisionEngine(k.Key)
        );
    }

    public DarkraiseGoogleVisionEngine Get()
    {
        var instance = GetTrial();
        if (instance != null)
        {
            instance.Features = "TEXT_DETECTION";
            return instance;
        }

        var key = _apiKeys[_currentKeyIndex++];
        _logger.Debug($"Using Google Cloud API key ({key.Email})");
        instance = _apiInstances[key.Key];
        instance.Features = AvailableFeatures[_currentFeatureIndex++];

        if (_currentKeyIndex >= _apiKeys.Length)
            _currentKeyIndex = 0;
        if (_currentFeatureIndex >= AvailableFeatures.Length)
            _currentFeatureIndex = 0;

        return instance;
    }

    public DarkraiseGoogleVisionEngine? GetTrial()
    {
        var key = _apiKeys.FirstOrDefault(
            x => x.TrialStarted.HasValue && x.TrialStarted.Value.AddDays(90) >= DateTime.UtcNow
        );
        return key != null ? _apiInstances[key.Key] : null;
    }
}
