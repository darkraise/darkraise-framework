using System.Globalization;
using Darkraise.Inference.Translation;

namespace Darkraise.Inference.Cli;

/// <summary>Says what a model is, what it runs on, and which graphics cards there are.</summary>
internal static class InfoCommand
{
    internal static Task<int> RunAsync(CommandLine line)
    {
        ModelOptions options = new(line);
        string path = line.TakeArguments(1, 1)[0];
        if (EmbedderOptions.IsEmbedder(path))
        {
            using EmbeddingModel model = options.LoadEmbedder(path);
            WriteModel(model.Info, model.Device, "vectors", $"{model.Dimensions} numbers");
        }
        else if (ModelOptions.IsLanguageModel(path))
        {
            using LanguageModel model = options.LoadLanguageModel(path);
            WriteModel(model.Info, model.Device, "chat template", YesOrNo(model.Info.HasChatTemplate));
        }
        else
        {
            using MarianTranslator translator = options.Load(path);
            WriteModel(translator.Info, translator.Device, "markers", YesOrNo(translator.Info.KnowsMarkers));
        }

        foreach (GpuDevice card in GpuDevices.List())
            Write("graphics card", card.WhyUnusable is { } why ? $"{card.Name}: {why}" : card.Name);
        return Task.FromResult(0);
    }

    private static void WriteModel(LocalModelInfo info, ComputeDevice device, string ability, string value)
    {
        Write("name", info.Name);
        Write("architecture", info.Architecture);
        Write("parameters", info.Parameters.ToString("N0", CultureInfo.InvariantCulture));
        Write("layers", info.LayerCount.ToString(CultureInfo.InvariantCulture));
        Write("context", $"{info.ContextLength} tokens");
        Write("weights", info.WeightTypes);
        Write(ability, value);
        Write("device", $"{device.Name} ({device.Backend}, {device.Details})");
        if (device.FallbackReason is { } reason)
            Write("fallback", reason);
    }

    private static string YesOrNo(bool value) => value ? "yes" : "no";

    private static void Write(string name, string value) => Console.Out.WriteLine($"{name + ':', -15}{value}");
}
