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

    /// <summary>Whether a path is that of a language model, and not of a translator, which has the file <c>source.spm</c>.</summary>
    internal static bool IsLanguageModel(string path) =>
        File.Exists(path) || (Directory.Exists(path) && !File.Exists(Path.Combine(path, "source.spm")));

    internal LanguageModel LoadLanguageModel(string path)
    {
        RefuseThoseOfTranslators();
        return LanguageModel.Load(path, _device.Configure);
    }

    internal EmbeddingModel LoadEmbedder(string path)
    {
        RefuseThoseOfTranslators();
        return EmbeddingModel.Load(path, _device.Configure);
    }

    internal MarianTranslator Load(string path) => MarianTranslator.Load(path, Configure);

    private void RefuseThoseOfTranslators()
    {
        if (_beams is not null || _category is not null || _usesWholeVocabulary || IsSpaceRangers)
            throw new UsageException("--beams, --category, --whole-vocabulary and --space-rangers are for translators");
    }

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
