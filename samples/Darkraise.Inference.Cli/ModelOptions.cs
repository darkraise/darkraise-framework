using Darkraise.Games.SpaceRanger.Translation;
using Darkraise.Inference.Translation;

namespace Darkraise.Inference.Cli;

/// <summary>The options that every command with a model has.</summary>
internal sealed class ModelOptions
{
    private readonly int? _threads;
    private readonly int? _beams;
    private readonly string? _category;
    private readonly DevicePreference _device;
    private readonly bool _usesWholeVocabulary;

    internal ModelOptions(CommandLine line)
    {
        _threads = line.TakeNumber("--threads");
        _beams = line.TakeNumber("--beams");
        _category = line.TakeValue("--category");
        bool prefersGpu = line.TakeFlag("--gpu");
        _device =
            line.TakeFlag("--require-gpu") ? DevicePreference.RequireGpu
            : prefersGpu ? DevicePreference.PreferGpu
            : DevicePreference.Cpu;
        _usesWholeVocabulary = line.TakeFlag("--whole-vocabulary");
        IsSpaceRangers = line.TakeFlag("--space-rangers");
    }

    internal bool IsSpaceRangers { get; set; }

    internal MarianTranslator Load(string path) => MarianTranslator.Load(path, Configure);

    private void Configure(MarianTranslatorOptions options)
    {
        if (IsSpaceRangers)
            SpaceRangerText.Configure(options);
        options.Threads = _threads ?? options.Threads;
        options.Beams = _beams ?? options.Beams;
        options.Category = _category;
        options.Device = _device;
        options.UseWholeVocabulary = _usesWholeVocabulary;
    }
}
