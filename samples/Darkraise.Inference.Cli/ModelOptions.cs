using Darkraise.Games.SpaceRanger.Translation;
using Darkraise.Inference.Translation;

namespace Darkraise.Inference.Cli;

/// <summary>The options that every command with a translator has.</summary>
internal sealed class ModelOptions
{
    private readonly DeviceOptions _device;
    private readonly int? _beams;
    private readonly string? _category;
    private readonly bool _usesWholeVocabulary;

    internal ModelOptions(CommandLine line)
    {
        _device = new DeviceOptions(line);
        _beams = line.TakeNumber("--beams");
        _category = line.TakeValue("--category");
        _usesWholeVocabulary = line.TakeFlag("--whole-vocabulary");
        IsSpaceRangers = line.TakeFlag("--space-rangers");
    }

    internal bool IsSpaceRangers { get; set; }

    internal MarianTranslator Load(string path) => MarianTranslator.Load(path, Configure);

    private void Configure(MarianTranslatorOptions options)
    {
        if (IsSpaceRangers)
            SpaceRangerText.Configure(options);
        _device.Configure(options);
        options.Beams = _beams ?? options.Beams;
        options.Category = _category;
        options.UseWholeVocabulary = _usesWholeVocabulary;
    }
}
